package io.github.center2055.onionhop.core.tor

import org.junit.Assert.assertEquals
import org.junit.Test

/** The lines have the form of Tor's cached-microdesc-consensus and geoip files. */
class ExitCountryTest {
    private val relayList = """
        network-status-version 3 microdesc
        known-flags Authority BadExit Exit Fast Guard Running Valid
        r onlyguard AAAA 2038-01-01 00:00:00 192.0.2.7 9001 0
        m digest
        s Fast Guard Running Valid
        r exit BBBB 2038-01-01 00:00:00 198.51.100.200 443 0
        a [2001:db8::1]:443
        s Exit Fast Running Valid
        r badexit CCCC 2038-01-01 00:00:00 203.0.113.1 443 0
        s BadExit Exit Fast Running Valid
    """.trimIndent()

    // 192.0.2.0/24, 198.51.100.0/25, 198.51.100.128/25 and 203.0.113.0/24
    private val geoIp = """
        # A comment
        3221225984,3221226239,SE
        3325256704,3325256831,FR
        3325256832,3325256959,JP
        3405803776,3405804031,DE
    """.trimIndent()

    private fun hasExit(country: String, relays: String = relayList) =
        hasExitIn(country, relays.lineSequence(), geoIp.lineSequence())

    @Test fun `finds a country with an exit`() = assertEquals(listOf(true, true), listOf("jp", "JP").map { hasExit(it) })

    @Test fun `other relays, bad exits and neighbours do not count`() =
        assertEquals(listOf(false, false, false, false), listOf("se", "de", "fr", "xx").map { hasExit(it) })

    @Test fun `a list without any exit says nothing about the country`() {
        assertEquals(true, hasExit("se", relays = ""))
        assertEquals(true, hasExit("se", relays = "r broken\ns Exit"))
    }
}
