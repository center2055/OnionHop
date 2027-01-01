package io.github.center2055.onionhop.net

import java.io.IOException
import java.net.InetSocketAddress
import java.net.ServerSocket
import kotlin.concurrent.thread
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow

/**
 * The local port where the tunnel hands its traffic to Tor. While no Tor listens there, this app does and turns every
 * connection away. Otherwise another app could take the port, pretend to be Tor and read what the tunnel carries.
 */
class SocksPort {
    private val _number = MutableStateFlow(ANY)
    private var guard: Guard? = null

    /** Changes only when another app was faster. Tor and the tunnel both have to follow then. */
    val number: StateFlow<Int> = _number.asStateFlow()

    /**
     * Call it whenever Tor is not running. [avoid] are ports that another part of this app listens on, such as the
     * public proxy ports; the tunnel must never take one of them, or the public listener would look taken.
     */
    @Synchronized
    fun guard(avoid: Set<Int> = emptySet()) {
        guard?.let {
            if (it.socket.localPort !in avoid) return
            release()
        }
        val socket = listenOn(number.value, avoid) ?: listenOn(ANY, avoid) ?: return
        _number.value = socket.localPort
        guard = Guard(socket, thread(isDaemon = true, name = "socks-port") { turnAwayAll(socket) })
    }

    /** Frees the port for a Tor that starts right after this, or because there is no tunnel any more. */
    @Synchronized
    fun release() {
        guard?.run {
            socket.close()
            // The port is only free once nobody waits for connections there any more.
            thread.join(RELEASE_LIMIT_MILLIS)
        }
        guard = null
    }

    private fun listenOn(port: Int, avoid: Set<Int>): ServerSocket? {
        if (port in avoid) return null
        repeat(MAX_BIND_TRIES) {
            val socket = ServerSocket()
            try {
                // Connections of the last Tor count as using the port for a minute after it has ended.
                socket.reuseAddress = true
                socket.bind(InetSocketAddress(LOOPBACK, port))
            } catch (_: IOException) {
                socket.close()
                return null
            }
            if (socket.localPort !in avoid) return socket
            // The system chose one of the reserved ports for the random port. Try another one.
            socket.close()
        }
        return null
    }

    private fun turnAwayAll(socket: ServerSocket) {
        try {
            // Closing without lingering resets the connection, so apps see at once that it failed.
            while (true) socket.accept().use { it.setSoLinger(true, 0) }
        } catch (_: IOException) {
            // Released. After any other error the port still belongs to this app, which is what counts.
        }
    }

    private class Guard(val socket: ServerSocket, val thread: Thread)

    private companion object {
        const val ANY = 0
        const val RELEASE_LIMIT_MILLIS = 1_000L
        const val MAX_BIND_TRIES = 32
    }
}
