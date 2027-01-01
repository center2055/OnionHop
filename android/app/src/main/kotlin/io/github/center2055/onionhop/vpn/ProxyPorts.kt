package io.github.center2055.onionhop.vpn

import io.github.center2055.onionhop.core.tor.TorrcWriter
import java.io.IOException
import java.net.InetSocketAddress
import java.net.ServerSocket

/**
 * Returns the first of the given public proxy ports that cannot be bound on [host], or null when all are free.
 *
 * Tor exits when one of its listeners cannot bind, and the existing retry only changes the tunnel's random internal
 * port. Checking the public ports before starting Tor lets the UI name the exact port and ask the user to close the
 * other proxy instead of reporting a generic Tor failure. The check is best effort: another app can still take the
 * port between this bind and Tor's own bind; that race keeps the ordinary Tor start failure path. The temporary
 * socket is closed immediately and never listens, so it does not affect Tor's later bind.
 *
 * Connections of the last Tor may still be in TIME_WAIT on the public port for a minute after it ended. A listener
 * with SO_REUSEADDR can bind beside them, so the check must allow that too; otherwise a port nobody listens on looks
 * taken right after a reconnect. An active listener still makes the bind fail.
 */
internal fun busyProxyPort(
    host: String,
    ports: List<Int> = listOf(TorrcWriter.PROXY_SOCKS_PORT, TorrcWriter.PROXY_HTTP_PORT),
): Int? {
    for (port in ports) {
        try {
            ServerSocket().use { socket ->
                socket.reuseAddress = true
                socket.bind(InetSocketAddress(host, port))
            }
        } catch (_: IOException) {
            return port
        }
    }
    return null
}
