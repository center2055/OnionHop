package io.github.center2055.onionhop.vpn

import java.net.InetAddress
import java.net.ServerSocket
import java.net.Socket
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assume.assumeTrue
import org.junit.Test

class ProxyPortsTest {
    @Test
    fun `the first busy port is reported and free ports pass`() {
        val busy = ServerSocket(0, 1, InetAddress.getByName("127.0.0.1"))
        val free = ServerSocket(0, 1, InetAddress.getByName("127.0.0.1")).use { it.localPort }
        try {
            assertNull(busyProxyPort("127.0.0.1", listOf(free)))
            assertEquals(busy.localPort, busyProxyPort("127.0.0.1", listOf(busy.localPort)))
            assertEquals(busy.localPort, busyProxyPort("127.0.0.1", listOf(free, busy.localPort)))
        } finally {
            busy.close()
        }
    }

    @Test
    fun `a port that only has old connections in TIME_WAIT is free`() {
        assumeTrue(
            "TIME_WAIT and SO_REUSEADDR have the Linux meaning",
            System.getProperty("os.name").orEmpty().startsWith("Linux"),
        )
        val address = InetAddress.getByName("127.0.0.1")
        val server = ServerSocket(0, 1, address)
        val port = server.localPort
        val client = Socket(address, port)
        try {
            val accepted = server.accept()
            server.close()
            // The server side closes first and keeps the port in TIME_WAIT; the client closes after it saw the end.
            accepted.close()
            assertEquals(-1, client.getInputStream().read())
            client.close()
            assertNull(busyProxyPort("127.0.0.1", listOf(port)))
        } finally {
            client.close()
            server.close()
        }
    }
}
