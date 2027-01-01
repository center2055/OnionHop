package io.github.center2055.onionhop.vpn

import io.github.center2055.onionhop.FailReason
import io.github.center2055.onionhop.core.tor.TorrcWriter

/**
 * The public SOCKS5/HTTP CONNECT listeners of one connection run.
 *
 * The listeners belong to Tor, but their ports, the local-network switch and the "already taken" preflight are a
 * separate concern from the tunnel. This class owns those details; a strategy decides when to use them.
 */
internal class ProxyConnection(
    private val ctx: ConnectionRunContext,
    options: VpnOptions,
) {
    val allowLan = options.allowLanProxy
    val socksPort = options.proxySocksPort
    val httpPort = options.proxyHttpPort

    /** Ports the tunnel's own internal port must never take. */
    val reservedPorts: Set<Int> get() = setOf(socksPort, httpPort)

    /** A public listener that Tor could not bind; the internal port is the attempt runner's to retry. */
    fun publicPort(port: Int): Int? = port.takeIf { it in reservedPorts }

    /** Keeps the internal port away from both public ports while this run uses them. */
    fun guardPorts() {
        ctx.parts.socksPort.guard(reservedPorts)
    }

    /**
     * Stops this run's old Tor before checking the public ports, so it is not mistaken for another app. Returns the
     * failure that must end the attempt, or null when both listeners can be opened.
     */
    suspend fun beforeAttempt(): ConnectOutcome.Failed? {
        ctx.stopSession()
        busyProxyPort(
            TorrcWriter.proxyHost(allowLan),
            listOf(socksPort, httpPort),
        )?.let { port ->
            return ConnectOutcome.Failed(FailReason.PROXY_PORT_TAKEN, proxyPort = port)
        }
        return null
    }

    /** Adds this run's public listeners to the request that starts Tor. */
    fun request(base: ConnectRequest): ConnectRequest = base.copy(
        proxyEnabled = true,
        proxyAllowLan = allowLan,
        proxySocksPort = socksPort,
        proxyHttpPort = httpPort,
    )
}
