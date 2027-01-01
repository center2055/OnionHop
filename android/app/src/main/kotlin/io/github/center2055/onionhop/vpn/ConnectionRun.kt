package io.github.center2055.onionhop.vpn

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
import io.github.center2055.onionhop.engine.TorStartException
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
    override val parts: ConnectionParts,
    private val service: StateFlow<ConnectionHost?>,
    private val state: MutableStateFlow<ConnectionState>,
    override val trigger: ConnectTrigger,
) : ConnectionRunContext {
    override val tunnel = parts.tunnel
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
    override var holdsTraffic = false

    /** Created once [run] knows the service and the settings; then fixed for the lifetime of this run. */
    private lateinit var strategy: ConnectionStrategy

    private var failures = 0
    private var lastConnectionWasShort = false

    override val host: ConnectionHost? get() = service.value
    override val currentState: ConnectionState get() = state.value

    override fun log(line: String) = parts.log(line)

    override fun updateState(transform: (ConnectionState) -> ConnectionState) = state.update(transform)

    override fun showChecking(transport: Transport) = show(ConnectProgress.Checking(transport))

    override suspend fun closeTunnel() = tunnel.close()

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
        // The strategy decides what this run exposes. Android's always-on VPN/lockdown keeps its meaning: the system
        // requires the TUN even in Proxy mode, which then becomes VPN + Proxy. A reconnect stays on the service that
        // is already running, so a tunnelled mode on a service without a TUN falls back to proxy-only.
        strategy = parts.strategies.create(options.mode, host, trigger, this@ConnectionRun, options)
        keepsTrying = strategy.keepsTrying()
        strategy.start(this@ConnectionRun)
        // An open tunnel is left from before a reconnect. Closing it now would surprise the user.
        holdsTraffic = strategy.holdsTraffic(tunnel.isOpen, options.blockWhileConnecting)
        parts.socksPort.guard(strategy.reservedPorts())

        val following = launch { strategy.followSettings() }
        try {
            keepConnected()
        } finally {
            following.cancel()
            stopSession()
        }
    }

    /** Needed as long as the tunnel is open: the controller goes on with it after a failure that blocks the internet. */
    suspend fun followSettings(): Unit = strategy.followSettings()

    private suspend fun keepConnected(): Failed {
        while (true) {
            // Before waiting for a network, because the apps use a new one at once.
            strategy.holdTraffic(this)?.let { if (isFinal(it)) return failure(it) }
            val network = usableNetwork.await { state.value = NoInternet(tunnel.isOpen) }
            val failure = connectOn(network) ?: continue
            if (isFinal(failure.reason)) return failure
            // Only the user can choose another exit country, so this one has to be shown.
            val needsUser = failure.reason == FailReason.NO_EXIT
            state.value = lastTransport?.takeUnless { needsUser }?.let { Reconnecting(it, null, strategy.mode) } ?: failure
            pauseOn(network)
        }
    }

    private fun isFinal(reason: FailReason) =
        !keepsTrying || reason == FailReason.PERMISSION_DECLINED || reason == FailReason.PROXY_PORT_TAKEN

    /** Null if the next try can follow at once: any pause is over by then. */
    private suspend fun connectOn(network: NetworkStatus.Online): Failed? {
        strategy.holdTraffic(this)?.let { return failure(it) }
        state.value = lastTransport?.let { Reconnecting(it, null, strategy.mode) } ?: Preparing(tunnel.isOpen)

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
        strategy.afterReady(this)?.let { reason ->
            stopSession()
            return failure(reason)
        }
        stayConnected(network)
        return null
    }

    private suspend fun attempt(): ConnectOutcome = coroutineScope {
        strategy.beforeAttempt(this@ConnectionRun)?.let { return@coroutineScope it }
        // Progress may arrive late and from any thread. Passing it on from here keeps it out of later states.
        val progress = MutableStateFlow<ConnectProgress?>(null)
        val showing = launch { progress.filterNotNull().collect(::show) }
        exitCountry = parts.options.first().exitCountry
        val request = strategy.request(
            ConnectRequest(
                parts.socksPort, lastTransport.takeIf { failures == 0 }, exitCountry,
            ),
        )
        val outcome = surviving(ConnectOutcome.Failed(FailReason.INTERNAL), parts.log) {
            try {
                parts.connector.connect(request) { progress.value = it }
            } catch (e: TorStartException.PortInUse) {
                strategy.publicPort(e.port)?.let { port ->
                    ConnectOutcome.Failed(FailReason.PROXY_PORT_TAKEN, proxyPort = port)
                } ?: throw e
            }
        }
        // Kept here and not by the caller, who gets nothing if the network changes at this very moment.
        if (outcome is ConnectOutcome.Ready) session = outcome.session
        showing.cancel()
        outcome
    }

    private fun show(progress: ConnectProgress) {
        val reconnecting = lastTransport != null
        state.value = when (progress) {
            is ConnectProgress.Attempting ->
                if (reconnecting) {
                    Reconnecting(progress.transport, progress.bootstrap, strategy.mode)
                } else {
                    Connecting(
                        progress.transport, progress.attempt, progress.attempts, progress.bootstrap,
                        progress.lastFailure, tunnel.isOpen,
                    )
                }
            is ConnectProgress.Checking ->
                if (reconnecting) {
                    Reconnecting(progress.transport, Bootstrap(percent = 100, tag = "done"), strategy.mode)
                } else {
                    ConnectionState.Checking(progress.transport, tunnel.isOpen)
                }
        }
    }

    private suspend fun stayConnected(network: NetworkStatus.Online) {
        val session = checkNotNull(session)
        val since = parts.elapsedRealtime()
        keepsTrying = true
        strategy.onConnected(this)

        // A sign-in page that shows up only now does not matter: the connection works.
        val sameNetwork = { status: NetworkStatus -> status is NetworkStatus.Online && status.id == network.id }
        val reason = parts.networks.whileOn(network, sameNetwork) {
            surviving("an unexpected error", parts.log) { serve(session) }
        } ?: "the network changed"
        state.value = Reconnecting(session.transport, null, strategy.mode)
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
            strategy.startWatchers(this@ConnectionRun, this)
            exit.follow(parts.options, identityRequests)
        }
        val torEnded = launch { session.awaitEnd() }
        val reason = strategy.awaitEnd(torEnded)
        coroutineContext.cancelChildren()
        reason
    }

    /** With a fixed Private DNS server this waits until Android says that names work, but not for ever. */
    private suspend fun showConnected(transport: Transport) {
        val namesBlocked = strategy.namesBlocked(this, transport)
        lastTransport = transport
        val scope = parts.options.first().apps.toScope()
        state.value = Connected(
            parts.elapsedRealtime(), transport, exit = null, scope, namesBlocked, strategy.mode,
            proxyLan = strategy.proxyLan,
            proxySocksPort = strategy.proxySocksPort,
            proxyHttpPort = strategy.proxyHttpPort,
        )
        parts.log("Connected through ${transport.id}")
    }

    private fun showExit(exit: ExitInfo?, route: List<RouteHop>) {
        exitRoute = route
        state.update { if (it is Connected) it.copy(exit = exit) else it }
    }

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

    override suspend fun stopSession() {
        strategy.beforeTorStops()
        withContext(NonCancellable) { session?.stop() }
        session = null
        parts.socksPort.guard(strategy.reservedPorts())
        currentCoroutineContext().ensureActive()
    }

    private fun failure(reason: FailReason) = ConnectOutcome.Failed(reason).toState()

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
    }
}
