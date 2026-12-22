package io.github.center2055.onionhop.core.smart

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class CountryTest {
    @Test
    fun `built-in risk`() {
        listOf("CN", "IR", "TM").forEach { assertEquals(it, Risk.SEVERE, riskOf(it)) }
        listOf("RU", "BY", "AZ", "EG", "MM", "CU").forEach { assertEquals(it, Risk.RESTRICTED, riskOf(it)) }
        listOf("TR", "HK", "PK").forEach { assertEquals(it, Risk.MODERATE, riskOf(it)) }
        listOf("US", "DE", "", null).forEach { assertEquals(it, Risk.UNKNOWN, riskOf(it)) }
    }

    @Test
    fun `time zones`() {
        val expected = mapOf(
            "Asia/Tehran" to "IR",
            "Europe/Moscow" to "RU",
            "Asia/Shanghai" to "CN",
            "Asia/Urumqi" to "CN",
            "Asia/Ashgabat" to "TM",
            "Asia/Qyzylorda" to "KZ",
            "Asia/Anadyr" to "RU",
            "Europe/Berlin" to null,
            "Asia/Bishkek" to null,
            "Europe/Kyiv" to null,
            "" to null,
            null to null,
        )
        expected.forEach { (zone, country) -> assertEquals(zone, country, countryOfTimeZone(zone)) }
    }

    @Test
    fun `the setting beats everything`() {
        val signals = CountrySignals(setting = "de", network = "ir", remembered = "CN", timeZoneId = "Asia/Tehran")
        assertEquals(CountryChoice("DE", CountrySource.SETTING), chooseCountry(signals))
    }

    @Test
    fun `the most censored source wins a disagreement`() {
        assertEquals(
            CountryChoice("IR", CountrySource.TIME_ZONE),
            chooseCountry(CountrySignals(network = "de", timeZoneId = "Asia/Tehran")),
        )
        assertEquals(
            CountryChoice("IR", CountrySource.NETWORK),
            chooseCountry(CountrySignals(network = "ir", timeZoneId = "Europe/Berlin")),
        )
        assertEquals(
            CountryChoice("RU", CountrySource.REMEMBERED),
            chooseCountry(CountrySignals(remembered = "RU", timeZoneId = "Europe/Istanbul")),
        )
    }

    @Test
    fun `the more trusted source wins a tie`() {
        assertEquals(
            CountryChoice("IR", CountrySource.NETWORK),
            chooseCountry(CountrySignals(network = "ir", timeZoneId = "Asia/Shanghai")),
        )
    }

    @Test
    fun `the SIM counts only while roaming on mobile data`() {
        val onWifi = CountrySignals(network = "de", sim = "cn")
        assertEquals(CountryChoice("DE", CountrySource.NETWORK), chooseCountry(onWifi))
        val roaming = onWifi.copy(onRoamingMobileData = true)
        assertEquals(CountryChoice("CN", CountrySource.SIM), chooseCountry(roaming))
    }

    @Test
    fun `without telephony the time zone decides`() {
        val signals = CountrySignals(network = "", sim = "", timeZoneId = "Asia/Tehran")
        assertEquals(CountryChoice("IR", CountrySource.TIME_ZONE), chooseCountry(signals))
    }

    @Test
    fun `nothing usable means no country`() {
        assertNull(chooseCountry(CountrySignals(network = "xyz", timeZoneId = "Europe/Berlin")))
    }

    @Test
    fun `only the setting and the network are worth remembering`() {
        assertEquals("IR", CountrySignals(setting = "ir", network = "de").reliable)
        assertEquals("DE", CountrySignals(network = "de", remembered = "IR").reliable)
        assertNull(CountrySignals(sim = "ir", onRoamingMobileData = true, timeZoneId = "Asia/Tehran").reliable)
    }
}
