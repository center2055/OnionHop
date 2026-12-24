package io.github.center2055.onionhop.core.map

import io.github.center2055.onionhop.core.Transport.OBFS4
import io.github.center2055.onionhop.core.Transport.VANILLA
import io.github.center2055.onionhop.core.Transport.WEBTUNNEL
import io.github.center2055.onionhop.core.bridge.obfs4
import io.github.center2055.onionhop.core.bridge.vanilla
import io.github.center2055.onionhop.core.bridge.webtunnel
import kotlin.random.Random
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class CollectorTest {
    private fun choose(lines: List<String>) = Collector.choose(lines.joinToString("\n"), OBFS4, Random(1))

    @Test
    fun `takes at most 60 bridges, each from its own network`() {
        val lines = (1..100).flatMap { listOf(obfs4("1.$it.3.4:443"), obfs4("1.$it.9.9:443")) }
        val chosen = checkNotNull(choose(lines))
        assertEquals(60, chosen.size)
        assertEquals(60, chosen.map { it.host.split('.')[1] }.toSet().size)
    }

    @Test
    fun `takes one webtunnel bridge for each website`() {
        val lines = (1..30).flatMap { site -> listOf("/a", "/b").map { webtunnel("[2001:db8::1]:443", "https://w$site.example$it") } }
        assertEquals(30, Collector.choose(lines.joinToString("\n"), WEBTUNNEL, Random(1))?.size)
    }

    @Test
    fun `takes one vanilla bridge for each network and nothing else`() {
        val lines = (1..30).flatMap { listOf(vanilla("1.$it.3.4:9001"), vanilla("1.$it.9.9:443"), obfs4("2.$it.3.4:443")) }
        val chosen = checkNotNull(Collector.choose(lines.joinToString("\n"), VANILLA, Random(1)))
        assertEquals(30, chosen.size)
        assertTrue(chosen.all { it.transport == VANILLA })
    }

    @Test
    fun `refuses a list that is nearly empty, for something else or no list at all`() {
        assertNull(choose((1..19).map { obfs4("1.$it.3.4:443") }))
        assertNull(choose((1..30).map { webtunnel("[2001:db8::1]:443", "https://w$it.example/x") }))
        assertNull(choose((1..30).map { vanilla("1.$it.3.4:9001") }))
        assertNull(choose(listOf("<html>blocked</html>")))
    }

    @Test
    fun `has an address on both mirrors`() {
        assertEquals(2, Collector.urls(WEBTUNNEL).size)
        assertTrue(Collector.urls(VANILLA).all { it.endsWith("/bridge/vanilla_tested.txt") })
        assertTrue(Collector.urls(OBFS4).all { it.startsWith("https://") && it.endsWith("/bridge/obfs4_tested.txt") })
    }
}
