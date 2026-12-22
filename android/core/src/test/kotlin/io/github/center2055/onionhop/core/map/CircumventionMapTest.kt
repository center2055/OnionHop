package io.github.center2055.onionhop.core.map

import io.github.center2055.onionhop.core.Transport.MEEK
import io.github.center2055.onionhop.core.Transport.OBFS4
import io.github.center2055.onionhop.core.Transport.SNOWFLAKE
import io.github.center2055.onionhop.core.Transport.WEBTUNNEL
import io.github.center2055.onionhop.core.bridge.asset
import io.github.center2055.onionhop.core.bridge.obfs4
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Test

class CircumventionMapTest {
    private val map = CircumventionMap.parse(asset("map.json"))!!

    @Test
    fun `reads all countries of the shipped map`() {
        assertEquals(setOf("by", "cn", "eg", "hk", "ir", "mm", "ru", "tm"), map.countryCodes)
        assertNull(map["de"])
        assertNotNull(map["IR"])
    }

    @Test
    fun `keeps Tor's order and lines`() {
        fun counts(country: String) = map[country]!!.byTransport.map { (transport, lines) -> transport to lines.size }
        assertEquals(listOf(WEBTUNNEL to 0, SNOWFLAKE to 2, OBFS4 to 0), counts("ir"))
        assertEquals(listOf(WEBTUNNEL to 0, SNOWFLAKE to 4, OBFS4 to 0), counts("cn"))
        assertEquals(listOf(SNOWFLAKE to 4, WEBTUNNEL to 0, OBFS4 to 0), counts("ru"))
        assertEquals(listOf(OBFS4 to 0, SNOWFLAKE to 0), counts("eg"))
        assertEquals("meek and meek-azure are one", listOf(SNOWFLAKE to 2, OBFS4 to 0, MEEK to 1), counts("tm"))
    }

    @Test
    fun `leaves out what it does not know`() {
        val json = """{"XX":{"new":1,"settings":[
            {"bridges":{"type":"conjure","source":"builtin"}},
            {"bridges":{"type":"obfs4","source":"bridgedb","bridge_strings":["${obfs4("1.2.3.4:443")}","broken",
                "${obfs4("1.2.3.5:443")}\nSocksPort 0.0.0.0:9050"]}}]},
            "yy":{"settings":[]},"zz":{"settings":null}}"""
        val parsed = CircumventionMap.parse(json)!!
        assertEquals(setOf("xx"), parsed.countryCodes)
        assertEquals(listOf(OBFS4), parsed["xx"]!!.transports)
        assertEquals(listOf(obfs4("1.2.3.4:443"), obfs4("1.2.3.5:443")), parsed["xx"]!!.lines.map { it.raw })
    }

    @Test
    fun `gives null for damaged maps`() {
        for (json in listOf("", "{}", "[]", "<html></html>", """{"ir":{"settings":[{"bridges":{}}]}}""", """{"ir":""")) {
            assertNull(json, CircumventionMap.parse(json))
        }
    }
}
