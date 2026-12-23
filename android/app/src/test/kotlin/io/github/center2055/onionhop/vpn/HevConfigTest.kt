package io.github.center2055.onionhop.vpn

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Test

class HevConfigTest {
    @Test
    fun `the file is exactly what the tunnel was tested with`() {
        val expected = """
            |tunnel:
            |  mtu: 8500
            |  icmp: 'off'
            |socks5:
            |  address: 127.0.0.1
            |  port: 4321
            |  udp: 'reject'
            |mapdns:
            |  address: 198.18.0.2
            |  port: 53
            |  network: 241.0.0.0
            |  netmask: 255.0.0.0
            |  cache-size: 10000
            |misc:
            |  connect-timeout: 5000
            |  tcp-read-write-timeout: 3600000
            |  max-session-count: 1024
            |  log-level: error
            |
        """.trimMargin()
        assertEquals(expected, hevConfig(socksPort = 4321, epoch = 241))
    }

    /** With a user name Tor would put the tunnel on other routes than the exit lookup. */
    @Test
    fun `there is no user name`() {
        assertFalse(Regex("username|password|log-file").containsMatchIn(hevConfig(1, 241)))
    }

    @Test
    fun `the epoch goes round without 240 and 255`() {
        assertEquals(241, HevEpoch.after(0))
        val round = generateSequence(241, HevEpoch::after).take(15).toList()
        assertEquals((241..254) + 241, round)
    }
}
