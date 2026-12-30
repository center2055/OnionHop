package io.github.center2055.onionhop.vpn

import java.net.InetAddress
import java.net.ServerSocket
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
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
}
