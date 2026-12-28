package io.github.center2055.onionhop.core.bridge

import io.github.center2055.onionhop.core.Transport
import kotlin.random.Random
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class BridgeSelectorTest {
    private val snapshot = (1..40).map { valid(obfs4("5.6.7.$it:443")) }
    private val country = (1..2).map { valid(obfs4("8.8.8.$it:443")) }
    private val probed = snapshot.takeLast(2)

    private fun selector(seed: Int = 1) = BridgeSelector(Random(seed))

    @Test
    fun `takes country lines, then probed ones, then random ones`() {
        val sources = BridgeSources(country = country, probed = probed, snapshot = snapshot)
        val lines = selector().forAttempt(Transport.OBFS4, sources)
        assertEquals(country + probed, lines.take(4))
        assertEquals(BridgeSelector.MAX_LINES_PER_ATTEMPT, lines.toSet().size)
        assertTrue(snapshot.containsAll(lines.drop(4)))
        assertNotEquals(lines, selector(seed = 2).forAttempt(Transport.OBFS4, sources))
    }

    @Test
    fun `never takes more than the limits`() {
        val many = BridgeSources(own = snapshot, country = snapshot, probed = snapshot, snapshot = snapshot)
        for (sources in listOf(many, many.copy(own = emptyList()))) {
            assertEquals(6, selector().forAttempt(Transport.OBFS4, sources).size)
            assertEquals(8, selector().forProbe(Transport.OBFS4, sources).size)
        }
    }

    @Test
    fun `uses only the user's own bridges if there are any`() {
        val own = (1..8).map { valid(obfs4("9.9.9.$it:443")) }
        val sources = BridgeSources(own, country, probed = listOf(own[7], snapshot[0]), snapshot)
        val lines = selector().forAttempt(Transport.OBFS4, sources)
        assertEquals(own[7], lines.first())
        assertTrue(own.containsAll(lines))
        assertTrue(own.containsAll(selector().forProbe(Transport.OBFS4, sources)))
        assertEquals(emptyList<Any>(), selector().forAttempt(Transport.WEBTUNNEL, sources))
    }

    @Test
    fun `counts the attempts that it takes to try all lines`() {
        fun attempts(count: Int) = BridgeSelector.attemptsForAll(Transport.OBFS4, snapshot.take(count))
        assertEquals(listOf(0, 1, 1, 2, 7), listOf(0, 1, 6, 7, 40).map(::attempts))
        assertEquals("the same line twice", 1, BridgeSelector.attemptsForAll(Transport.OBFS4, snapshot.take(6) + snapshot[0]))
        assertEquals(0, BridgeSelector.attemptsForAll(Transport.WEBTUNNEL, snapshot))
    }

    @Test
    fun `probes country lines first`() {
        val lines = selector().forProbe(Transport.OBFS4, BridgeSources(country = country, snapshot = snapshot))
        assertEquals(country, lines.take(2))
    }

    @Test
    fun `gives nothing for a transport without lines`() {
        val sources = BridgeSources(country = country, snapshot = snapshot)
        assertEquals(emptyList<Any>(), selector().forAttempt(Transport.SNOWFLAKE, sources))
        assertEquals(emptyList<Any>(), selector().forAttempt(Transport.DIRECT, sources))
    }

    @Test
    fun `takes one line per address because Tor would drop the better one`() {
        val broker = "url=https://1098762253.rsc.cdn77.org"
        val fromCountry = valid(snowflake("$broker fronts=a.example,b.example"))
        val builtIn = valid(snowflake("$broker fronts=c.example"))
        val sources = BridgeSources(country = listOf(fromCountry), snapshot = listOf(builtIn))
        val lines = selector().forAttempt(Transport.SNOWFLAKE, sources, deadFronts = setOf("a.example"))
        assertEquals(listOf(snowflake("$broker fronts=b.example")), lines.map { it.raw })
    }

    @Test
    fun `takes the same webtunnel bridge once`() {
        val lines = listOf("[2001:db8::1]:443", "[2001:db8::2]:443").map { valid(webtunnel(it, "https://a.example/x")) }
        assertEquals(1, selector().forAttempt(Transport.WEBTUNNEL, BridgeSources(snapshot = lines)).size)
    }

    @Test
    fun `scans each bridge of the chosen kinds once, in a new order each time`() {
        val website = valid(webtunnel("192.0.2.1:443", "https://example.com/a"))
        val sameWebsite = valid(webtunnel("192.0.2.2:443", "https://example.com/a"))
        val sameAddress = valid(obfs4("5.6.7.1:443").replace("iat-mode=0", "iat-mode=1"))
        val lines = snapshot + snapshot + sameAddress + website + sameWebsite + valid(snowflake("url=https://broker.example/ fronts=a.example"))

        val obfs4Only = selector().forScan(setOf(Transport.OBFS4), lines)
        assertEquals(snapshot.map { it.host }.sorted(), obfs4Only.map { it.host }.sorted())
        assertNotEquals(obfs4Only, selector(seed = 2).forScan(setOf(Transport.OBFS4), lines))

        val both = selector().forScan(setOf(Transport.OBFS4, Transport.WEBTUNNEL), lines)
        assertEquals(snapshot.size + 1, both.size)
        assertEquals(1, both.count { it.transport == Transport.WEBTUNNEL })
    }

    @Test
    fun `a scan asks vanilla bridges last`() {
        val plain = (1..20).map { valid(vanilla("9.9.9.$it:9001")) }
        val lines = selector().forScan(setOf(Transport.OBFS4, Transport.VANILLA), plain + snapshot)
        assertEquals(snapshot.toSet(), lines.take(snapshot.size).toSet())
        assertEquals(plain.toSet(), lines.drop(snapshot.size).toSet())
        assertNotEquals(plain, lines.drop(snapshot.size))
    }

    @Test
    fun `vanilla bridges are only for an attempt that asks for them`() {
        val plain = (1..20).map { valid(vanilla("9.9.9.$it:9001")) }
        val sources = BridgeSources(snapshot = plain + snapshot)
        assertEquals(6, selector().forAttempt(Transport.VANILLA, sources).count { it.transport == Transport.VANILLA })
        for (transport in Transport.entries - Transport.VANILLA) {
            assertTrue(selector().forAttempt(transport, sources).none { it.transport == Transport.VANILLA })
        }
    }
}
