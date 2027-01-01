package io.github.center2055.onionhop.vpn

import io.github.center2055.onionhop.FailReason
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.settings.ConnectionMode
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job

/**
 * What one connection run exposes to the apps and how it keeps that exposure alive.
 *
 * The shared driver owns Tor, retries, network changes and the state. A strategy owns the mode-specific parts:
 * whether a TUN exists, whether the public proxy listeners are opened, how traffic is held before Tor is ready and
 * what has to be watched while it is connected. A strategy is created once per run and is never switched while
 * running, so a settings change cannot alter a live connection.
 */
internal interface ConnectionStrategy {
    /** The mode this run actually uses, after always-on and host limitations have been applied. */
    val mode: ConnectionMode

    /** Public proxy details as of the start of the run; [mode] says whether they are actually exposed. */
    val proxyLan: Boolean
    val proxySocksPort: Int
    val proxyHttpPort: Int

    /** Whether failures are retried without the user pressing Connect again. */
    fun keepsTrying(): Boolean

    /** Whether traffic must be blocked now. Called once before the first network wait and before every attempt. */
    fun holdsTraffic(tunnelOpen: Boolean, blockWhileConnecting: Boolean): Boolean

    /** Closes a stale tunnel, turns names off and reserves the ports this run needs. */
    suspend fun start(ctx: ConnectionRunContext)

    /** Runs for the whole run; modes without a tunnel return at once. */
    suspend fun followSettings() {}

    /** Opens the tunnel again if traffic is currently held. Returns why it could not. */
    suspend fun holdTraffic(ctx: ConnectionRunContext): FailReason? = null

    /** Checks this run's own prerequisites before asking Tor to start. */
    suspend fun beforeAttempt(ctx: ConnectionRunContext): ConnectOutcome.Failed? = null

    /** Adds this mode's listeners to the request that starts Tor. */
    fun request(base: ConnectRequest): ConnectRequest = base

    /** Brings the mode's surfaces up once Tor is ready, or says why it cannot. */
    suspend fun afterReady(ctx: ConnectionRunContext): FailReason? = null

    /** Accepts the public port that Tor could not bind, when that port belongs to this run. */
    fun publicPort(port: Int): Int? = null

    /** Ports the internal SOCKS port must avoid while this run is active. */
    fun reservedPorts(): Set<Int> = emptySet()

    /** Applies the steady-state traffic policy after Tor has carried traffic at least once. */
    fun onConnected(ctx: ConnectionRunContext) {}

    /** With a fixed Private DNS server: checks names and reports whether Android cannot reach it. */
    suspend fun namesBlocked(ctx: ConnectionRunContext, transport: Transport): Boolean = false

    /** Starts mode-specific watchers that live as long as the connected session. */
    fun startWatchers(ctx: ConnectionRunContext, scope: CoroutineScope) {}

    /** Waits until Tor or one of this mode's surfaces ends and returns the reason to log. */
    suspend fun awaitEnd(torEnded: Job): String {
        torEnded.join()
        return "Tor stopped carrying traffic"
    }

    /** Turns names off before Tor is stopped, so Android does not keep checking a server that is going away. */
    suspend fun beforeTorStops() {}
}

/**
 * Proxy-only: Tor runs without a TUN and exposes the configured public listeners. No app is captured, so DNS and
 * setting changes are not this mode's business, and failures keep retrying until the user disconnects.
 */
internal class ProxyStrategy(private val proxy: ProxyConnection) : ConnectionStrategy {
    override val mode = ConnectionMode.PROXY
    override val proxyLan = proxy.allowLan
    override val proxySocksPort = proxy.socksPort
    override val proxyHttpPort = proxy.httpPort

    override fun keepsTrying() = true

    override fun holdsTraffic(tunnelOpen: Boolean, blockWhileConnecting: Boolean) = false

    override suspend fun start(ctx: ConnectionRunContext) {
        // A tunnel from an earlier VPN run must never outlive a proxy-only reconnect.
        ctx.closeTunnel()
        proxy.guardPorts()
    }

    override suspend fun beforeAttempt(ctx: ConnectionRunContext) = proxy.beforeAttempt()

    override fun request(base: ConnectRequest) = proxy.request(base)

    override fun publicPort(port: Int) = proxy.publicPort(port)

    override fun reservedPorts() = proxy.reservedPorts

    override fun onConnected(ctx: ConnectionRunContext) {
        ctx.holdsTraffic = false
    }
}

/**
 * VPN-only: apps are captured by the TUN and no public listeners are opened. The retry policy and traffic holding
 * are the upstream behaviour: only always-on/system starts keep trying, and traffic is held while needed.
 */
internal class VpnStrategy(
    private val tunnel: TunnelConnection,
    private val trigger: ConnectTrigger,
    private val alwaysOn: Boolean,
    options: VpnOptions,
) : ConnectionStrategy {
    override val mode = ConnectionMode.VPN
    override val proxyLan = options.allowLanProxy
    override val proxySocksPort = options.proxySocksPort
    override val proxyHttpPort = options.proxyHttpPort

    override fun keepsTrying() = trigger == ConnectTrigger.SYSTEM || alwaysOn

    override fun holdsTraffic(tunnelOpen: Boolean, blockWhileConnecting: Boolean) =
        keepsTrying() || tunnelOpen || blockWhileConnecting

    override suspend fun start(ctx: ConnectionRunContext) = tunnel.start()

    override suspend fun followSettings() = tunnel.followSettings()

    override suspend fun holdTraffic(ctx: ConnectionRunContext): FailReason? =
        if (ctx.holdsTraffic) tunnel.open() else null

    override suspend fun afterReady(ctx: ConnectionRunContext) = tunnel.afterReady()

    override fun onConnected(ctx: ConnectionRunContext) {
        ctx.holdsTraffic = true
    }

    override suspend fun namesBlocked(ctx: ConnectionRunContext, transport: Transport) = tunnel.namesBlocked(transport)

    override fun startWatchers(ctx: ConnectionRunContext, scope: CoroutineScope) = tunnel.startWatchers(scope)

    override suspend fun awaitEnd(torEnded: Job) = tunnel.awaitEnd(torEnded)

    override suspend fun beforeTorStops() = tunnel.beforeTorStops()
}

/**
 * VPN and proxy together. It composes the same two helpers as the single-surface strategies, so this mode cannot
 * drift from their tunnel or listener behaviour; only the combination is its own decision.
 */
internal class VpnAndProxyStrategy(
    private val tunnel: TunnelConnection,
    private val proxy: ProxyConnection,
    private val trigger: ConnectTrigger,
    private val alwaysOn: Boolean,
) : ConnectionStrategy {
    override val mode = ConnectionMode.VPN_AND_PROXY
    override val proxyLan = proxy.allowLan
    override val proxySocksPort = proxy.socksPort
    override val proxyHttpPort = proxy.httpPort

    override fun keepsTrying() = trigger == ConnectTrigger.SYSTEM || alwaysOn

    override fun holdsTraffic(tunnelOpen: Boolean, blockWhileConnecting: Boolean) =
        keepsTrying() || tunnelOpen || blockWhileConnecting

    override suspend fun start(ctx: ConnectionRunContext) {
        tunnel.start()
        proxy.guardPorts()
    }

    override suspend fun followSettings() = tunnel.followSettings()

    override suspend fun holdTraffic(ctx: ConnectionRunContext): FailReason? =
        if (ctx.holdsTraffic) tunnel.open() else null

    override suspend fun beforeAttempt(ctx: ConnectionRunContext) = proxy.beforeAttempt()

    override fun request(base: ConnectRequest) = proxy.request(base)

    override suspend fun afterReady(ctx: ConnectionRunContext) = tunnel.afterReady()

    override fun publicPort(port: Int) = proxy.publicPort(port)

    override fun reservedPorts() = proxy.reservedPorts

    override fun onConnected(ctx: ConnectionRunContext) {
        ctx.holdsTraffic = true
    }

    override suspend fun namesBlocked(ctx: ConnectionRunContext, transport: Transport) = tunnel.namesBlocked(transport)

    override fun startWatchers(ctx: ConnectionRunContext, scope: CoroutineScope) = tunnel.startWatchers(scope)

    override suspend fun awaitEnd(torEnded: Job) = tunnel.awaitEnd(torEnded)

    override suspend fun beforeTorStops() = tunnel.beforeTorStops()
}

/**
 * Creates the strategy for one run (factory method). The effective mode is resolved here, before construction, so
 * callers cannot accidentally give a proxy-only strategy to a service that has a TUN or the other way round.
 */
class ConnectionStrategyFactory {
    internal fun create(
        requested: ConnectionMode,
        host: ConnectionHost,
        trigger: ConnectTrigger,
        ctx: ConnectionRunContext,
        options: VpnOptions,
    ): ConnectionStrategy {
        val alwaysOn = host.systemVpn.alwaysOn || host.systemVpn.lockdown
        return when (effectiveConnectionMode(requested, host, alwaysOn)) {
            ConnectionMode.PROXY -> ProxyStrategy(ProxyConnection(ctx, options))
            ConnectionMode.VPN -> VpnStrategy(TunnelConnection(ctx), trigger, alwaysOn, options)
            ConnectionMode.VPN_AND_PROXY ->
                VpnAndProxyStrategy(TunnelConnection(ctx), ProxyConnection(ctx, options), trigger, alwaysOn)
        }
    }
}

/**
 * Which mode a run really uses. Android's always-on VPN/lockdown requires the TUN even when the user chose Proxy,
 * which then becomes VPN + Proxy. A tunnelled mode on a service that cannot open a TUN falls back to proxy-only,
 * because a reconnect must stay on the service that is already running.
 */
internal fun effectiveConnectionMode(
    requested: ConnectionMode,
    host: ConnectionHost,
    alwaysOn: Boolean,
): ConnectionMode {
    val wanted = if (requested == ConnectionMode.PROXY && alwaysOn) ConnectionMode.VPN_AND_PROXY else requested
    return if (wanted.usesVpn && host !is TunnelHost) ConnectionMode.PROXY else wanted
}
