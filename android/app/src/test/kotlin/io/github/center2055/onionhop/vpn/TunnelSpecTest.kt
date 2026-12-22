package io.github.center2055.onionhop.vpn

import java.net.InetAddress
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class TunnelSpecTest {
    private val torBrowser = "org.torproject.torbrowser"

    private fun apps(rule: AppRule, lockdown: Boolean = false) =
        tunnelSpec(VpnOptions(apps = rule), "own", lockdown).apps

    @Test
    fun `this app and apps with their own Tor stay outside`() {
        assertEquals(AppFilter.Exclude(APPS_WITH_OWN_TOR + "own"), apps(AppRule.All))
        assertEquals(AppFilter.Exclude(APPS_WITH_OWN_TOR + "own" + "a"), apps(AppRule.Except(setOf("a"))))
        assertEquals(AppFilter.Allow(setOf("a")), apps(AppRule.Only(setOf("a", "own", torBrowser))))
    }

    @Test
    fun `under lockdown only this app stays outside`() {
        assertEquals(AppFilter.Exclude(setOf("own")), apps(AppRule.All, lockdown = true))
        assertEquals(AppFilter.Exclude(setOf("own", "a")), apps(AppRule.Except(setOf("a")), lockdown = true))
        assertEquals(AppFilter.Allow(setOf(torBrowser)), apps(AppRule.Only(setOf(torBrowser)), lockdown = true))
    }

    @Test
    fun `a chosen app that is installed again makes a different tunnel`() {
        val options = VpnOptions(apps = AppRule.Only(setOf("a", "missing")))
        fun spec(uid: Int) = tunnelSpec(options.withUids { name -> uid.takeIf { name == "a" } }, "own", lockdown = false)

        assertEquals(setOf(10_100), spec(10_100).uids)
        assertEquals(spec(10_100), spec(10_100))
        assertNotEquals(spec(10_100), spec(10_200))
    }

    @Test
    fun `the routes around the home network cover everything else exactly once`() {
        val inside = TunnelAddresses.ALL_BUT_LOCAL_NETWORKS
        assertEquals(40, inside.size)
        assertEquals(1L shl 32, (inside + TunnelAddresses.LOCAL_NETWORKS).sumOf { 1L shl (32 - it.prefix) })

        val ranges = (inside + TunnelAddresses.LOCAL_NETWORKS).map { it.range() }.sortedBy { it.first }
        assertTrue(ranges.zipWithNext().all { (a, b) -> a.last + 1 == b.first })
        for (address in listOf(TunnelAddresses.DNS, "241.0.0.1", "254.255.255.255", "1.1.1.1")) {
            assertTrue(address, inside.any { number(address) in it.range() })
        }
        assertFalse(inside.any { number("192.168.1.1") in it.range() })
    }

    private fun number(address: String) =
        InetAddress.getByName(address).address.fold(0L) { sum, byte -> (sum shl 8) or (byte.toLong() and 0xff) }

    private fun Route.range() = number(address).let { it until it + (1L shl (32 - prefix)) }
}
