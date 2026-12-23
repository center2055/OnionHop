package io.github.center2055.onionhop.vpn

import io.github.center2055.onionhop.AppScope
import io.github.center2055.onionhop.ConnectionState
import io.github.center2055.onionhop.ConnectionState.Connected
import io.github.center2055.onionhop.ConnectionState.Connecting
import io.github.center2055.onionhop.ConnectionState.Failed
import io.github.center2055.onionhop.ConnectionState.NoInternet
import io.github.center2055.onionhop.ConnectionState.Preparing
import io.github.center2055.onionhop.ConnectionState.Reconnecting
import io.github.center2055.onionhop.ExitInfo
import io.github.center2055.onionhop.FailReason
import io.github.center2055.onionhop.core.Bootstrap
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.engine.RouteHop
import io.github.center2055.onionhop.net.NetworkStatus
import io.github.center2055.onionhop.net.UsableNetwork
import io.github.center2055.onionhop.net.whileOn
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.cancelChildren
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.delay
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.filterNotNull
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.selects.select
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull

/**
 * One connection from pressing Connect until it is given up: connects, stays connected and reconnects. The tunnel
 * outlives it, because only the controller may close that.
 */
internal class ConnectionRun(
    private val parts: ConnectionParts,
    private val service: StateFlow<TunnelHost?>,
    private val state: MutableStateFlow<ConnectionState>,
    private val trigger: ConnectTrigger,
) {
    private val tunnel = parts.tunnel
    private val usableNetwork = UsableNetwork(parts.networks, parts.standby::awaitAlarm)
    private val retryRequests = Channel<Unit>(Channel.CONFLATED)
    private val identityRequests = Channel<Unit>(Channel.CONFLATED)

    private var exitCountry: String? = null
    private var session: TorSession? = null

    /** Not null once this run has been connected. */
    private var lastTransport: Transport? = null
    private var keepsTrying = false
    private var holdsTraffic = false
    private var failures = 0
    private var lastConnectionWasShort = false

    fun retryNow() {
        retryRequests.trySend(Unit)
    }

    fun newIdentity() {
        if (state.value is Connected) identityRequests.trySend(Unit)
    }

    suspend fun route(): List<RouteHop> = if (state.value is Connected) session?.route().orEmpty() else emptyList()

    /** Returns only when it gives up. */
    suspend fun run(): Failed = coroutineScope {
        val host = withTimeoutOrNull(SERVICE_LIMIT_MILLIS) { service.filterNotNull().first() }
            ?: return@coroutineScope failure(FailReason.INTERNAL)
        keepsTrying = trigger == ConnectTrigger.SYSTEM || host.systemVpn.alwaysOn || host.systemVpn.lockdown
        // An open tunnel is left from before a reconnect. Closing it now would surprise the user.
        holdsTraffic = keepsTrying || tunnel.isOpen || parts.options.first().blockWhileConnecting
        parts.socksPort.guard()

        val following = launch { followSettings() }
        try {
            keepConnected()
        } finally {
            following.cancel()
            stopSession()
        }
    }

    /** Needed as long as the tunnel is open: the controller goes on with it after a failure that blocks the internet. */
    suspend fun followSettings(): Unit = coroutineScope {
        launch { followTunnelSettings() }
        launch { followSocksPort() }
    }

    private suspend fun keepConnected(): Failed {
        while (true) {
            // Before waiting for a network, because the apps use a new one at once.
            if (holdsTraffic) openTunnel()?.let { if (isFinal(it)) return failure(it) }
            val network = usableNetwork.await { state.value = NoInternet(tunnel.isOpen) }
            val failure = connectOn(network) ?: continue
            if (isFinal(failure.reason)) return failure
            // Only the user can choose another exit country, so this one has to be shown.
            val needsUser = failure.reason == FailReason.NO_EXIT
            state.value = lastTransport?.takeUnless { needsUser }?.let { Reconnecting(it, null) } ?: failure
            pauseOn(network)
        }
    }

    private fun isFinal(reason: FailReason) = !keepsTrying || reason == FailReason.PERMISSION_DECLINED

    /** Null if the next try can follow at once: any pause is over by then. */
    private suspend fun connectOn(network: NetworkStatus.Online): Failed? {
        if (holdsTraffic) openTunnel()?.let { return failure(it) }
        state.value = lastTransport?.let { Reconnecting(it, null) } ?: Preparing(tunnel.isOpen)

        when (val outcome = parts.networks.whileOn(network) { parts.standby.stayAwake { attempt() } }) {
            null -> {
                stopSession()
                parts.log("The network changed, starting over")
                failures = 0
                return null
            }
            is ConnectOutcome.Failed -> return outcome.toState()
            ConnectOutcome.NoInternet -> {
                state.value = NoInternet(tunnel.isOpen)
                pauseOn(network, longest = NO_INTERNET_PAUSE_MILLIS)
                return null
            }
            is ConnectOutcome.Ready -> Unit
        }
        openTunnel()?.let { reason ->
            stopSession()
            return failure(reason)
        }
        stayConnected(network)
        return null
    }

    private suspend fun attempt(): ConnectOutcome = coroutineScope {
        // Progress may arrive late and from any thread. Passing it on from here keeps it out of later states.
        val progress = MutableStateFlow<ConnectProgress?>(null)
        val showing = launch { progress.filterNotNull().collect(::show) }
        exitCountry = parts.options.first().exitCountry
        val request = ConnectRequest(parts.socksPort, lastTransport.takeIf { failures == 0 }, exitCountry)
        val outcome = surviving(ConnectOutcome.Failed(FailReason.INTERNAL)) {
            parts.connector.connect(request) { progress.value = it }
        }
        // Kept here and not by the caller, who gets nothing if the network changes at this very moment.
        if (outcome is ConnectOutcome.Ready) session = outcome.session
        showing.cancel()
        outcome
    }

    /** An exception that ends the process would also close the tunnel and let traffic out. */
    private suspend fun <T> surviving(fallback: T, block: suspend () -> T): T = try {
        block()
    } catch (e: Exception) {
        currentCoroutineContext().ensureActive()
        parts.log("Unexpected error: ${e.javaClass.name}")
        fallback
    }

    private fun show(progress: ConnectProgress) {
        val reconnecting = lastTransport != null
        state.value = when (progress) {
            is ConnectProgress.Attempting ->
                if (reconnecting) {
                    Reconnecting(progress.transport, progress.bootstrap)
                } else {
                    Connecting(
                        progress.transport, progress.attempt, progress.attempts, progress.bootstrap,
                        progress.lastFailure, tunnel.isOpen,
                    )
                }
            is ConnectProgress.Checking ->
                if (reconnecting) {
                    Reconnecting(progress.transport, Bootstrap(percent = 100, tag = "done"))
                } else {
                    ConnectionState.Checking(progress.transport, tunnel.isOpen)
                }
        }
    }

    private suspend fun stayConnected(network: NetworkStatus.Online) {
        val session = checkNotNull(session)
        val since = parts.elapsedRealtime()
        keepsTrying = true
        holdsTraffic = true
        lastTransport = session.transport
        state.value = Connected(since, session.transport, exit = null, parts.options.first().apps.toScope())
        parts.log("Connected through ${session.transport.id}")

        // A sign-in page that shows up only now does not matter: the connection works.
        val sameNetwork = { status: NetworkStatus -> status is NetworkStatus.Online && status.id == network.id }
        val reason = parts.networks.whileOn(network, sameNetwork) {
            surviving("an unexpected error") { serve(session) }
        } ?: "the network changed"
        state.value = Reconnecting(session.transport, null)
        parts.log("Connection lost: $reason")
        stopSession()

        val isShort = parts.elapsedRealtime() - since < STABLE_AFTER_MILLIS
        // Reconnect at once, but not again and again if Tor dies every time.
        if (isShort && lastConnectionWasShort) pauseOn(network) else failures = 0
        lastConnectionWasShort = isShort
    }

    /** Returns why the connection ended. */
    private suspend fun serve(session: TorSession): String = coroutineScope {
        val exit = ExitFollower(session, exitCountry, parts.exits, ::showExit)
        launch { exit.follow(parts.options, identityRequests) }
        val torEnded = launch { session.awaitEnd() }
        val tunnelEnded = launch { while (tunnel.isWorking()) delay(TUNNEL_CHECK_MILLIS) }
        val reason = select {
            torEnded.onJoin { "Tor stopped carrying traffic" }
            tunnelEnded.onJoin { "the tunnel stopped" }
        }
        coroutineContext.cancelChildren()
        reason
    }

    private fun showExit(exit: ExitInfo?) = state.update { if (it is Connected) it.copy(exit = exit) else it }

    /** Null if the tunnel is open. */
    private suspend fun openTunnel(): FailReason? {
        val host = service.value ?: return FailReason.INTERNAL
        val spec = tunnelSpec(parts.options.first(), host.ownPackage, host.systemVpn.lockdown)
        val result = surviving(TunSession.Result.NOT_WORKING) {
            tunnel.open(host, spec, parts.socksPort.number.value)
        }
        if (result != TunSession.Result.OPEN) parts.log("Tunnel: $result")
        return when (result) {
            TunSession.Result.OPEN -> null
            TunSession.Result.NO_PERMISSION -> FailReason.PERMISSION_DECLINED
            TunSession.Result.NO_APPS, TunSession.Result.NOT_WORKING -> FailReason.INTERNAL
        }
    }

    /** Applies a changed app list or home network setting without a gap, and blocks as soon as the user wants that. */
    private suspend fun followTunnelSettings() = parts.options.collectLatest { options ->
        delay(SETTINGS_SETTLE_MILLIS)
        val startsBlocking = options.blockWhileConnecting && !holdsTraffic
        if (startsBlocking) holdsTraffic = true
        if ((startsBlocking || tunnel.isOpen) && openTunnel() == null) {
            state.update { it.withOpenTunnel(options.apps.toScope()) }
        }
    }

    private fun ConnectionState.withOpenTunnel(scope: AppScope) = when (this) {
        is Connected -> copy(scope = scope)
        is Preparing -> copy(holdsTraffic = true)
        is Connecting -> copy(holdsTraffic = true)
        is ConnectionState.Checking -> copy(holdsTraffic = true)
        is NoInternet -> copy(holdsTraffic = true)
        else -> this
    }

    /** At once: whoever has taken the old port gets what the tunnel sends there. */
    private suspend fun followSocksPort(): Nothing =
        parts.socksPort.number.collect { if (tunnel.isOpen) openTunnel() }

    private suspend fun pauseOn(network: NetworkStatus.Online, longest: Long = RETRY_PAUSES_MILLIS.last()) {
        val pause = RETRY_PAUSES_MILLIS[failures.coerceAtMost(RETRY_PAUSES_MILLIS.lastIndex)].coerceAtMost(longest)
        failures++
        parts.log("Next try in ${pause / 1_000} s")
        retryRequests.tryReceive()
        withTimeoutOrNull(pause) {
            parts.networks.whileOn(network) { awaitNextTry(pause) }
        }
        if (parts.networks.status.value != network) failures = 0
    }

    /** Returns early if somebody asks for the next try, or turns the screen on and so may need the internet. */
    private suspend fun awaitNextTry(pause: Long) = coroutineScope {
        val asked = launch { retryRequests.receive() }
        val timeIsUp = launch { parts.standby.awaitAlarm(pause) }
        val screenIsOn = launch {
            launch { parts.standby.awaitScreenOn() }
            delay(RETRY_PAUSES_MILLIS.first())
        }
        select {
            asked.onJoin {}
            timeIsUp.onJoin {}
            screenIsOn.onJoin {}
        }
        coroutineContext.cancelChildren()
    }

    private suspend fun stopSession() {
        withContext(NonCancellable) { session?.stop() }
        session = null
        parts.socksPort.guard()
        currentCoroutineContext().ensureActive()
    }

    private fun failure(reason: FailReason) = ConnectOutcome.Failed(reason).toState()

    private fun ConnectOutcome.Failed.toState() = Failed(
        reason, furthestPercent, transport, attempts,
        holdsTraffic = holdsTraffic && tunnel.isOpen && reason != FailReason.PERMISSION_DECLINED,
    )

    private companion object {
        val RETRY_PAUSES_MILLIS = longArrayOf(15_000, 30_000, 60_000, 120_000, 300_000)

        /** Without internet a try is short, and Android does not tell when a line behind the Wi-Fi is back. */
        const val NO_INTERNET_PAUSE_MILLIS = 60_000L
        const val SERVICE_LIMIT_MILLIS = 10_000L
        const val STABLE_AFTER_MILLIS = 60_000L
        const val TUNNEL_CHECK_MILLIS = 5_000L
        const val SETTINGS_SETTLE_MILLIS = 1_000L
    }
}
