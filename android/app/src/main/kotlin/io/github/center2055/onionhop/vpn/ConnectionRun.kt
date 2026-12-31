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
import io.github.center2055.onionhop.core.tor.TorrcWriter
import io.github.center2055.onionhop.engine.RouteHop
import io.github.center2055.onionhop.engine.TorStartException
import io.github.center2055.onionhop.net.NetworkStatus
import io.github.center2055.onionhop.net.UsableNetwork
import io.github.center2055.onionhop.net.whileOn
import io.github.center2055.onionhop.settings.ConnectionMode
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
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.filterNotNull
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.map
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
    private val service: StateFlow<ConnectionHost?>,
    private val state: MutableStateFlow<ConnectionState>,
    private val trigger: ConnectTrigger,
) {
    private val tunnel = parts.tunnel
    private val usableNetwork = UsableNetwork(parts.networks, parts.standby::awaitAlarm)
    private val retryRequests = Channel<Unit>(Channel.CONFLATED)
    private val identityRequests = Channel<Unit>(Channel.CONFLATED)

    private var exitCountry: String? = null
    private var session: TorSession? = null

    /** The way to the exit that the state shows. It stays with that exit even after Tor has closed this circuit. */
    private var exitRoute: List<RouteHop> = emptyList()

    /** Not null once this run has been connected. */
    private var lastTransport: Transport? = null
    private var keepsTrying = false
    private var holdsTraffic = false

    /**
     * False when the connection does not capture apps. Read once when [run] starts so a settings change cannot turn
     * a live session into a different mode. The VPN interface, name answers and Private DNS checks are all skipped
     * then; Tor still runs and the public SOCKS/HTTP listeners stay usable.
     */
    private var useVpn = true

    /** Whether this run opens the public proxy listeners. Fixed for the lifetime of the run. */
    private var proxyEnabled = false

    /** Whether those listeners accept the local network. Also fixed for the lifetime of the run. */
    private var proxyAllowLan = false

    /** Public ports of this run. Changing the setting applies to the next run, not to a running Tor. */
    private var proxySocksPort = TorrcWriter.PROXY_SOCKS_PORT
    private var proxyHttpPort = TorrcWriter.PROXY_HTTP_PORT

    /** The mode this run actually uses, after always-on/lockdown may have forced the tunnel. */
    private var mode = ConnectionMode.VPN

    /** Null until this run has decided it for the first time. */
    private var namesAreOn: Boolean? = null
    private var failures = 0
    private var lastConnectionWasShort = false

    fun retryNow() {
        retryRequests.trySend(Unit)
    }

    fun newIdentity() {
        if (state.value is Connected) identityRequests.trySend(Unit)
    }

    suspend fun route(): List<RouteHop> {
        val connected = state.value as? Connected ?: return emptyList()
        val exit = connected.exit ?: return newestRoute()
        // Without a route of its own the next one that ends in the same country does, instead of none until the next lookup.
        return exitRoute.ifEmpty { newestRoute().takeIf { it.lastOrNull()?.countryCode == exit.countryCode }.orEmpty() }
    }

    /** Right after the user has chosen another exit country there can still be a circuit to the old one. */
    private suspend fun newestRoute(): List<RouteHop> {
        val route = session?.route().orEmpty()
        val chosen = parts.options.first().exitCountry ?: return route
        return route.takeIf { it.lastOrNull()?.countryCode in setOf(chosen, null) }.orEmpty()
    }

    /** Returns only when it gives up. */
    suspend fun run(): Failed = coroutineScope {
        val host = withTimeoutOrNull(SERVICE_LIMIT_MILLIS) { service.filterNotNull().first() }
            ?: return@coroutineScope failure(FailReason.INTERNAL)
        val options = parts.options.first()
        val alwaysOn = host.systemVpn.alwaysOn || host.systemVpn.lockdown
        // Android's always-on VPN/lockdown keeps its meaning: the system requires the TUN even in Proxy mode, which
        // then effectively becomes VPN + Proxy. A user-started proxy without always-on stays proxy-only.
        // A reconnect stays on the service that is already running: a change to a tunnelled mode needs a full
        // disconnect and connect, because only the VPN service can establish a TUN.
        val wanted = if (options.mode == ConnectionMode.PROXY && alwaysOn) ConnectionMode.VPN_AND_PROXY else options.mode
        mode = if (wanted.usesVpn && host !is TunnelHost) ConnectionMode.PROXY else wanted
        useVpn = mode.usesVpn
        proxyEnabled = mode.usesProxy
        proxyAllowLan = options.allowLanProxy
        proxySocksPort = options.proxySocksPort
        proxyHttpPort = options.proxyHttpPort
        // Proxy-only is explicitly started by the user and has no traffic to leak, so it keeps trying until it is
        // disconnected. VPN behaviour is unchanged.
        keepsTrying = !useVpn || trigger == ConnectTrigger.SYSTEM || alwaysOn
        // A VPN tunnel opened by an earlier run may still be alive after Reconnect. Proxy-only must never keep it.
        if (!useVpn) tunnel.close()
        // An open tunnel is left from before a reconnect. Closing it now would surprise the user.
        holdsTraffic = useVpn && (keepsTrying || tunnel.isOpen || options.blockWhileConnecting)
        parts.socksPort.guard(reservedProxyPorts())
        if (useVpn) answerNames(false)

        val following = if (useVpn) launch { followSettings() } else null
        try {
            keepConnected()
        } finally {
            following?.cancel()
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
            state.value = lastTransport?.takeUnless { needsUser }?.let { Reconnecting(it, null, mode) } ?: failure
            pauseOn(network)
        }
    }

    private fun isFinal(reason: FailReason) =
        !keepsTrying || reason == FailReason.PERMISSION_DECLINED || reason == FailReason.PROXY_PORT_TAKEN

    /** Null if the next try can follow at once: any pause is over by then. */
    private suspend fun connectOn(network: NetworkStatus.Online): Failed? {
        if (holdsTraffic) openTunnel()?.let { return failure(it) }
        state.value = lastTransport?.let { Reconnecting(it, null, mode) } ?: Preparing(tunnel.isOpen)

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
        // Before the tunnel opens, so that Android's first question in a new one gets its answer.
        if (useVpn) {
            answerNames(true)
            openTunnel()?.let { reason ->
                stopSession()
                return failure(reason)
            }
            recheckNames()
        }
        stayConnected(network)
        return null
    }

    private suspend fun attempt(): ConnectOutcome = coroutineScope {
        if (proxyEnabled) {
            // The old Tor of this run may still hold the public ports. Preflight must not mistake it for another app.
            stopSession()
            busyProxyPort(
                TorrcWriter.proxyHost(proxyAllowLan),
                listOf(proxySocksPort, proxyHttpPort),
            )?.let { port ->
                return@coroutineScope ConnectOutcome.Failed(FailReason.PROXY_PORT_TAKEN, proxyPort = port)
            }
        }
        // Progress may arrive late and from any thread. Passing it on from here keeps it out of later states.
        val progress = MutableStateFlow<ConnectProgress?>(null)
        val showing = launch { progress.filterNotNull().collect(::show) }
        exitCountry = parts.options.first().exitCountry
        val request = ConnectRequest(
            parts.socksPort, lastTransport.takeIf { failures == 0 }, exitCountry, proxyEnabled, proxyAllowLan,
            proxySocksPort, proxyHttpPort,
        )
        val outcome = surviving(ConnectOutcome.Failed(FailReason.INTERNAL)) {
            try {
                parts.connector.connect(request) { progress.value = it }
            } catch (e: TorStartException.PortInUse) {
                publicProxyPort(e.port)?.let { port ->
                    ConnectOutcome.Failed(FailReason.PROXY_PORT_TAKEN, proxyPort = port)
                } ?: throw e
            }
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
                    Reconnecting(progress.transport, progress.bootstrap, mode)
                } else {
                    Connecting(
                        progress.transport, progress.attempt, progress.attempts, progress.bootstrap,
                        progress.lastFailure, tunnel.isOpen,
                    )
                }
            is ConnectProgress.Checking ->
                if (reconnecting) {
                    Reconnecting(progress.transport, Bootstrap(percent = 100, tag = "done"), mode)
                } else {
                    ConnectionState.Checking(progress.transport, tunnel.isOpen)
                }
        }
    }

    private suspend fun stayConnected(network: NetworkStatus.Online) {
        val session = checkNotNull(session)
        val since = parts.elapsedRealtime()
        keepsTrying = true
        // Proxy-only has no tunnel to hold traffic; keeping this false also stops later settings from opening one.
        holdsTraffic = useVpn

        // A sign-in page that shows up only now does not matter: the connection works.
        val sameNetwork = { status: NetworkStatus -> status is NetworkStatus.Online && status.id == network.id }
        val reason = parts.networks.whileOn(network, sameNetwork) {
            surviving("an unexpected error") { serve(session) }
        } ?: "the network changed"
        state.value = Reconnecting(session.transport, null, mode)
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
        launch {
            showConnected(session.transport)
            if (useVpn) launch { followNames() }
            exit.follow(parts.options, identityRequests)
        }
        val torEnded = launch { session.awaitEnd() }
        val tunnelEnded = if (useVpn) launch { while (tunnel.isWorking()) delay(TUNNEL_CHECK_MILLIS) } else null
        val reason = if (tunnelEnded != null) {
            select {
                torEnded.onJoin { "Tor stopped carrying traffic" }
                tunnelEnded.onJoin { "the tunnel stopped" }
            }
        } else {
            torEnded.join()
            "Tor stopped carrying traffic"
        }
        coroutineContext.cancelChildren()
        reason
    }

    /** With a fixed Private DNS server this waits until Android says that names work, but not for ever. */
    private suspend fun showConnected(transport: Transport) {
        val namesBlocked = useVpn && parts.names.hasFixedServer.value && !awaitNames(transport)
        lastTransport = transport
        val scope = parts.options.first().apps.toScope()
        state.value = Connected(
            parts.elapsedRealtime(), transport, exit = null, scope, namesBlocked, mode, proxyLan = proxyAllowLan,
            proxySocksPort = proxySocksPort, proxyHttpPort = proxyHttpPort,
        )
        parts.log("Connected through ${transport.id}")
    }

    private suspend fun awaitNames(transport: Transport): Boolean {
        show(ConnectProgress.Checking(transport))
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
            if (isDue) surviving(Unit) { parts.names.recheck() }
            looks++
            delay(NAMES_LOOK_MILLIS)
        }
    }

    private suspend fun namesWork(): Boolean = surviving(false) { parts.names.work() }

    private fun showNames(work: Boolean) {
        val connected = state.value as? Connected ?: return
        if (connected.namesBlocked != work) return
        state.value = connected.copy(namesBlocked = !work)
        logNames(work)
    }

    private fun logNames(work: Boolean) = parts.log("Names work: ${if (work) "yes" else "no"}")

    /**
     * Only while Tor is ready. With an answer before that, Android would check a fixed Private DNS server in vain and
     * then not again for a minute or longer.
     */
    private fun answerNames(on: Boolean) {
        if (on == namesAreOn) return
        namesAreOn = on
        tunnel.answerNames(on)
        parts.log(if (on) "Names on" else "Names off")
    }

    private suspend fun recheckNames() {
        if (!parts.names.hasFixedServer.value) return
        surviving(Unit) {
            parts.names.recheck()
            parts.log("Asked Android to check names again")
        }
    }

    private fun showExit(exit: ExitInfo?, route: List<RouteHop>) {
        exitRoute = route
        state.update { if (it is Connected) it.copy(exit = exit) else it }
    }

    /** Null if the tunnel is open. */
    private suspend fun openTunnel(): FailReason? {
        val host = service.value as? TunnelHost ?: return FailReason.INTERNAL
        val spec = tunnelSpec(parts.options.first(), host.ownPackage, host.systemVpn.lockdown)
        val result = surviving(TunSession.Result.NOT_WORKING) {
            tunnel.open(host, spec, parts.socksPort.number.value)
        }
        if (result != TunSession.Result.OPEN) parts.log("Tunnel: $result")
        // Android still has the address that the last engine gave out for the server. In the new one it means nothing.
        if (result == TunSession.Result.REPLACED && namesAreOn == true) recheckNames()
        return when (result) {
            TunSession.Result.OPEN, TunSession.Result.REPLACED -> null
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
        if (useVpn) answerNames(false)
        withContext(NonCancellable) { session?.stop() }
        session = null
        parts.socksPort.guard(reservedProxyPorts())
        currentCoroutineContext().ensureActive()
    }

    private fun failure(reason: FailReason) = ConnectOutcome.Failed(reason).toState()

    /** The tunnel's own port must never take one of the two public proxy ports. */
    private fun reservedProxyPorts(): Set<Int> =
        if (proxyEnabled) setOf(proxySocksPort, proxyHttpPort) else emptySet()

    /** A public listener that Tor could not bind; the internal port is the attempt runner's to retry. */
    private fun publicProxyPort(port: Int): Int? = port.takeIf { it in reservedProxyPorts() }

    private fun ConnectOutcome.Failed.toState() = Failed(
        reason, furthestPercent, transport, attempts,
        holdsTraffic = holdsTraffic && tunnel.isOpen && reason != FailReason.PERMISSION_DECLINED,
        proxyPort = proxyPort,
    )

    private companion object {
        val RETRY_PAUSES_MILLIS = longArrayOf(15_000, 30_000, 60_000, 120_000, 300_000)

        /** Without internet a try is short, and Android does not tell when a line behind the Wi-Fi is back. */
        const val NO_INTERNET_PAUSE_MILLIS = 60_000L
        const val SERVICE_LIMIT_MILLIS = 10_000L
        const val STABLE_AFTER_MILLIS = 60_000L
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
