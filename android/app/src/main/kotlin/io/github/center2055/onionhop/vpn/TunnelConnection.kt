package io.github.center2055.onionhop.vpn

import io.github.center2055.onionhop.AppScope
import io.github.center2055.onionhop.ConnectionState
import io.github.center2055.onionhop.ConnectionState.Connected
import io.github.center2055.onionhop.FailReason
import io.github.center2055.onionhop.core.Transport
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.cancelChildren
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch
import kotlinx.coroutines.selects.select
import kotlinx.coroutines.withTimeoutOrNull

/**
 * The VPN interface and everything that depends on it: opening the TUN, answering Android's name checks, following
 * app-list and SOCKS-port changes, and noticing when the tunnel stops working.
 *
 * It does not decide whether a connection should use a tunnel. A tunnel strategy owns that decision and calls these
 * operations; the shared driver only sees the strategy.
 */
internal class TunnelConnection(private val ctx: ConnectionRunContext) {
    private val parts = ctx.parts
    private val tunnel = ctx.tunnel

    /** Null until this run has decided it for the first time. */
    private var namesAreOn: Boolean? = null

    /** A run that uses a tunnel turns names off first; after ready it turns them on again. */
    fun start() = answerNames(false)

    suspend fun followSettings(): Unit = coroutineScope {
        launch { followTunnelSettings() }
        launch { followSocksPort() }
        Unit
    }

    suspend fun open(): FailReason? {
        val host = ctx.host as? TunnelHost ?: return FailReason.INTERNAL
        val spec = tunnelSpec(parts.options.first(), host.ownPackage, host.systemVpn.lockdown)
        val result = surviving(TunSession.Result.NOT_WORKING, ctx::log) {
            tunnel.open(host, spec, parts.socksPort.number.value)
        }
        if (result != TunSession.Result.OPEN) ctx.log("Tunnel: $result")
        // Android still has the address that the last engine gave out for the server. In the new one it means nothing.
        if (result == TunSession.Result.REPLACED && namesAreOn == true) recheckNames()
        return when (result) {
            TunSession.Result.OPEN, TunSession.Result.REPLACED -> null
            TunSession.Result.NO_PERMISSION -> FailReason.PERMISSION_DECLINED
            TunSession.Result.NO_APPS, TunSession.Result.NOT_WORKING -> FailReason.INTERNAL
        }
    }

    suspend fun afterReady(): FailReason? {
        // Before the tunnel opens, so that Android's first question in a new one gets its answer.
        answerNames(true)
        open()?.let { return it }
        recheckNames()
        return null
    }

    suspend fun beforeTorStops() = answerNames(false)

    /** With a fixed Private DNS server: checks names without stopping Tor, and says whether they are blocked. */
    suspend fun namesBlocked(transport: Transport): Boolean =
        parts.names.hasFixedServer.value && !awaitNames(transport)

    /** Starts the name watcher after the connected state has been shown. */
    fun startWatchers(scope: CoroutineScope) {
        scope.launch { followNames() }
    }

    /**
     * Waits until Tor or the tunnel ends. A tunnel mode must notice the second even when Tor keeps running, since
     * apps would otherwise silently lose their only way out.
     */
    suspend fun awaitEnd(torEnded: Job): String = coroutineScope {
        val tunnelEnded = launch { while (tunnel.isWorking()) delay(TUNNEL_CHECK_MILLIS) }
        val reason = select {
            torEnded.onJoin { "Tor stopped carrying traffic" }
            tunnelEnded.onJoin { "the tunnel stopped" }
        }
        coroutineContext.cancelChildren()
        reason
    }

    /** Applies a changed app list or home network setting without a gap, and blocks as soon as the user wants that. */
    private suspend fun followTunnelSettings() = parts.options.collectLatest { options ->
        delay(SETTINGS_SETTLE_MILLIS)
        val startsBlocking = options.blockWhileConnecting && !ctx.holdsTraffic
        if (startsBlocking) ctx.holdsTraffic = true
        if ((startsBlocking || tunnel.isOpen) && open() == null) {
            ctx.updateState { it.withOpenTunnel(options.apps.toScope()) }
        }
    }

    /** At once: whoever has taken the old port gets what the tunnel sends there. */
    private suspend fun followSocksPort(): Nothing =
        parts.socksPort.number.collect { if (tunnel.isOpen) open() }

    private fun ConnectionState.withOpenTunnel(scope: AppScope) = when (this) {
        is Connected -> copy(scope = scope)
        is ConnectionState.Preparing -> copy(holdsTraffic = true)
        is ConnectionState.Connecting -> copy(holdsTraffic = true)
        is ConnectionState.Checking -> copy(holdsTraffic = true)
        is ConnectionState.NoInternet -> copy(holdsTraffic = true)
        else -> this
    }

    /** With a fixed Private DNS server this waits until Android says that names work, but not for ever. */
    private suspend fun awaitNames(transport: Transport): Boolean {
        ctx.showChecking(transport)
        val work = withTimeoutOrNull(NAMES_LIMIT_MILLIS) {
            while (parts.names.hasFixedServer.value && !namesWork()) delay(NAMES_POLL_MILLIS)
        } != null
        logNames(work)
        return work
    }

    /** Starts over with another exit country, because there may be no exit in it that reaches the server. */
    private suspend fun followNames() {
        val exitCountries = parts.options.map { it.exitCountry }.distinctUntilChanged()
        combine(parts.names.hasFixedServer, exitCountries) { isFixed, _ -> isFixed }.collectLatest { isFixed ->
            if (isFixed) watchNames() else showNames(work = true)
        }
    }

    /**
     * A new tunnel and a new server always fail the first looks, because Android has to check them first. While names do
     * not work, its own checks can be ten minutes apart. Once they work, it never checks a VPN again. So it is asked:
     * often while they do not work, and otherwise soon after the start and then now and then.
     */
    private suspend fun watchNames(): Nothing {
        var looks = 0
        var failedLooks = 0
        while (true) {
            val work = namesWork()
            failedLooks = if (work) 0 else failedLooks + 1
            if (work || failedLooks > LOOKS_UNTIL_BLOCKED) showNames(work)
            val isDue = when {
                work -> looks % LOOKS_PER_ROUTINE_CHECK == LOOKS_PER_RECHECK
                else -> failedLooks % LOOKS_PER_RECHECK == 0
            }
            if (isDue) surviving(Unit, ctx::log) { parts.names.recheck() }
            looks++
            delay(NAMES_LOOK_MILLIS)
        }
    }

    private suspend fun namesWork(): Boolean = surviving(false, ctx::log) { parts.names.work() }

    private fun showNames(work: Boolean) {
        val connected = ctx.currentState as? Connected ?: return
        if (connected.namesBlocked != work) return
        ctx.updateState { if (it is Connected) it.copy(namesBlocked = !work) else it }
        logNames(work)
    }

    private fun logNames(work: Boolean) = ctx.log("Names work: ${if (work) "yes" else "no"}")

    /**
     * Only while Tor is ready. With an answer before that, Android would check a fixed Private DNS server in vain and
     * then not again for a minute or longer.
     */
    private fun answerNames(on: Boolean) {
        if (on == namesAreOn) return
        namesAreOn = on
        tunnel.answerNames(on)
        ctx.log(if (on) "Names on" else "Names off")
    }

    private suspend fun recheckNames() {
        if (!parts.names.hasFixedServer.value) return
        surviving(Unit, ctx::log) {
            parts.names.recheck()
            ctx.log("Asked Android to check names again")
        }
    }

    private companion object {
        const val TUNNEL_CHECK_MILLIS = 5_000L
        const val SETTINGS_SETTLE_MILLIS = 1_000L

        /** Android's check takes about a second if the server answers. */
        const val NAMES_LIMIT_MILLIS = 10_000L
        const val NAMES_POLL_MILLIS = 250L
        const val NAMES_LOOK_MILLIS = 2_000L
        const val LOOKS_UNTIL_BLOCKED = 5

        /** 30 s. Android keeps an unused connection to the server for 20 s, and with it the old exit. */
        const val LOOKS_PER_RECHECK = 15

        /** 5 minutes. */
        const val LOOKS_PER_ROUTINE_CHECK = 150
    }
}
