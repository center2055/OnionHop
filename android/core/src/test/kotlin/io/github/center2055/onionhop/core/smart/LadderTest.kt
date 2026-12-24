package io.github.center2055.onionhop.core.smart

import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.core.Transport.DIRECT
import io.github.center2055.onionhop.core.Transport.MEEK
import io.github.center2055.onionhop.core.Transport.OBFS4
import io.github.center2055.onionhop.core.Transport.SNOWFLAKE
import io.github.center2055.onionhop.core.Transport.VANILLA
import io.github.center2055.onionhop.core.Transport.WEBTUNNEL
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import kotlin.time.Duration
import kotlin.time.Duration.Companion.seconds

class LadderTest {
    private fun assertLadder(country: String?, vararg expected: Transport) =
        assertEquals(country, expected.toList(), Ladder.forCountry(country).transports)

    private fun Ladder.budgetOf(transport: Transport): Duration = steps.single { it.transport == transport }.budget

    @Test
    fun `order for every country group`() {
        listOf("IR", "CN").forEach { assertLadder(it, WEBTUNNEL, SNOWFLAKE, OBFS4, MEEK) }
        assertLadder("TM", SNOWFLAKE, OBFS4, MEEK, WEBTUNNEL)
        listOf("RU", "BY").forEach { assertLadder(it, SNOWFLAKE, WEBTUNNEL, OBFS4, DIRECT) }
        assertLadder("MM", WEBTUNNEL, OBFS4, SNOWFLAKE, DIRECT)
        listOf("AZ", "AE", "SY", "KZ", "UZ", "TJ").forEach { assertLadder(it, WEBTUNNEL, SNOWFLAKE, OBFS4, DIRECT) }
        listOf("EG", "SA", "VN", "ET", "CU").forEach { assertLadder(it, OBFS4, SNOWFLAKE, WEBTUNNEL, DIRECT) }
        listOf("HK", "PK", "TR", "IN", "ID", "BD", "QA", "BH", "OM", "JO", "KW", "IQ", "VE").forEach {
            assertLadder(it, DIRECT, OBFS4, SNOWFLAKE, WEBTUNNEL)
        }
        listOf("DE", null).forEach { assertLadder(it, DIRECT, OBFS4, SNOWFLAKE, WEBTUNNEL) }
    }

    @Test
    fun `severe countries never get direct Tor`() {
        listOf("IR", "CN", "TM").forEach { country ->
            assertFalse(DIRECT in Ladder.forCountry(country).transports)
            assertFalse(DIRECT in Ladder.forCountry(country, listOf(SNOWFLAKE, DIRECT)).transports)
            assertFalse(DIRECT in Ladder.forCountry(country).promote(DIRECT).transports)
        }
    }

    /** They show the provider that Tor is used. Not even Tor's map or the memory may bring them in. */
    @Test
    fun `Automatic never contains vanilla bridges`() {
        for (country in listOf(null, "DE", "TR", "EG", "RU", "MM", "CN", "IR", "TM")) {
            for (map in listOf(emptyList(), listOf(VANILLA), listOf(VANILLA, OBFS4, DIRECT))) {
                val ladder = Ladder.forCountry(country, map)
                val reordered = ladder.promote(VANILLA).sinkFailed(Transport.entries.toSet() - VANILLA)
                assertFalse("$country $map", VANILLA in ladder.transports + reordered.transports)
                assertFalse("$country $map", ladder.mayStartWith(VANILLA))
                assertEquals("$country $map", emptyList<Step>(), ladder.only(setOf(VANILLA)).steps)
            }
        }
    }

    @Test
    fun `budgets`() {
        val severe = Ladder.forCountry("IR")
        assertEquals(45.seconds, severe.budgetOf(WEBTUNNEL))
        assertEquals(90.seconds, severe.budgetOf(SNOWFLAKE))
        assertEquals(45.seconds, severe.budgetOf(OBFS4))
        assertEquals(60.seconds, severe.budgetOf(MEEK))
        assertEquals(30.seconds, Ladder.forCountry("RU").budgetOf(DIRECT))
        assertEquals(30.seconds, Ladder.forCountry("TR").budgetOf(DIRECT))
        assertEquals(90.seconds, Ladder.forCountry(null).budgetOf(DIRECT))
    }

    @Test
    fun `Tor's map replaces the built-in order and keeps the built-in risk`() {
        val ladder = Ladder.forCountry("IR", listOf(OBFS4, SNOWFLAKE))
        assertEquals(Risk.SEVERE, ladder.risk)
        assertEquals(listOf(OBFS4, SNOWFLAKE, WEBTUNNEL, MEEK), ladder.transports)
    }

    @Test
    fun `a country only Tor's map knows is at least moderate`() {
        val ladder = Ladder.forCountry("DE", listOf(WEBTUNNEL))
        assertEquals(Risk.MODERATE, ladder.risk)
        assertEquals(listOf(DIRECT, WEBTUNNEL, OBFS4, SNOWFLAKE), ladder.transports)
        assertEquals(30.seconds, ladder.budgetOf(DIRECT))
    }

    @Test
    fun `a transport chosen by the user stands alone`() {
        assertEquals(listOf(Step(OBFS4, 45.seconds)), Ladder.of(listOf(OBFS4)).steps)
        assertEquals(listOf(Step(DIRECT, 90.seconds)), Ladder.of(listOf(DIRECT)).steps)
        assertEquals(listOf(Step(VANILLA, 45.seconds)), Ladder.of(listOf(VANILLA)).steps)
    }

    @Test
    fun `many own bridges of one type get several attempts`() =
        assertEquals(listOf(OBFS4, WEBTUNNEL, OBFS4), Ladder.of(listOf(OBFS4, WEBTUNNEL, OBFS4)).transports)

    @Test
    fun `direct may lead after a move only where the provider may see it`() {
        assertTrue(Ladder.forCountry(null).mayStartWith(DIRECT))
        assertTrue(Ladder.forCountry("TR").mayStartWith(DIRECT))
        assertTrue(Ladder.of(listOf(DIRECT)).mayStartWith(DIRECT))
        assertFalse(Ladder.forCountry("RU").mayStartWith(DIRECT))
        assertFalse(Ladder.forCountry("IR").mayStartWith(DIRECT))
        assertTrue(Ladder.forCountry("RU").mayStartWith(OBFS4))
        assertFalse(Ladder.of(listOf(WEBTUNNEL)).mayStartWith(OBFS4))
    }

    @Test
    fun `own vanilla bridges lead only if there are no others`() {
        val mixed = Ladder.of(listOf(OBFS4, WEBTUNNEL, VANILLA))
        assertFalse(mixed.mayStartWith(VANILLA))
        assertEquals(mixed, mixed.promote(VANILLA))
        assertEquals(listOf(WEBTUNNEL, OBFS4, VANILLA), mixed.sinkFailed(setOf(OBFS4)).transports)
        assertEquals("not even if all others failed", mixed, mixed.sinkFailed(setOf(OBFS4, WEBTUNNEL)))
        assertTrue(Ladder.of(listOf(VANILLA)).mayStartWith(VANILLA))
    }

    @Test
    fun `dead transports sink and the rest keeps its order`() {
        val ladder = Ladder.forCountry("IR")
        assertEquals(
            listOf(SNOWFLAKE, OBFS4, MEEK, WEBTUNNEL),
            ladder.sinkUnreachable(mapOf(WEBTUNNEL to 0, SNOWFLAKE to 2, OBFS4 to 9, MEEK to 1)).transports,
        )
        assertEquals(
            listOf(WEBTUNNEL, SNOWFLAKE, MEEK, OBFS4),
            ladder.sinkUnreachable(mapOf(OBFS4 to 0)).transports,
        )
    }

    @Test
    fun `the number of reachable servers never ranks`() {
        val ladder = Ladder.forCountry("RU")
        assertEquals(ladder, ladder.sinkUnreachable(mapOf(SNOWFLAKE to 2, OBFS4 to 40)))
        assertEquals(ladder, ladder.sinkUnreachable(emptyMap()))
    }

    @Test
    fun `direct stays last in restricted countries`() {
        val ladder = Ladder.forCountry("RU").sinkUnreachable(mapOf(SNOWFLAKE to 0, WEBTUNNEL to 0))
        assertEquals(listOf(OBFS4, SNOWFLAKE, WEBTUNNEL, DIRECT), ladder.transports)
        assertEquals(listOf(SNOWFLAKE, WEBTUNNEL, OBFS4, DIRECT), ladder.sinkFailed(setOf(OBFS4)).transports)
        assertEquals(DIRECT, ladder.promote(DIRECT).transports.first())
    }

    @Test
    fun `failed direct sinks where direct comes first`() {
        val ladder = Ladder.forCountry(null).sinkFailed(setOf(DIRECT))
        assertEquals(listOf(OBFS4, SNOWFLAKE, WEBTUNNEL, DIRECT), ladder.transports)
    }

    @Test
    fun `failed transports sink in their old order`() {
        assertEquals(
            listOf(SNOWFLAKE, MEEK, WEBTUNNEL, OBFS4),
            Ladder.forCountry("IR").sinkFailed(setOf(OBFS4, WEBTUNNEL)).transports,
        )
        val ladder = Ladder.forCountry("IR")
        assertEquals("all failed is as good as none", ladder, ladder.sinkFailed(Transport.entries.toSet()))
    }

    @Test
    fun `the remembered winner leads`() {
        val ladder = Ladder.forCountry("IR")
        assertEquals(listOf(OBFS4, WEBTUNNEL, SNOWFLAKE, MEEK), ladder.promote(OBFS4).transports)
        assertEquals(ladder, ladder.promote(null))
    }

    @Test
    fun `reachability, failures and winner in a row`() {
        val raced = Ladder.forCountry("IR").sinkUnreachable(mapOf(WEBTUNNEL to 0, SNOWFLAKE to 2))
        val sunk = raced.sinkFailed(setOf(SNOWFLAKE))
        assertEquals(listOf(OBFS4, MEEK, WEBTUNNEL, SNOWFLAKE), sunk.transports)
        assertEquals(listOf(WEBTUNNEL, OBFS4, MEEK, SNOWFLAKE), sunk.promote(WEBTUNNEL).transports)
    }

    @Test
    fun `reachability is measured only where it helps`() {
        assertTrue(Ladder.forCountry("IR").needsReachabilityCheck)
        assertTrue(Ladder.forCountry("RU").needsReachabilityCheck)
        assertFalse(Ladder.forCountry("TR").needsReachabilityCheck)
        assertFalse(Ladder.forCountry(null).needsReachabilityCheck)
        assertFalse(Ladder.of(listOf(OBFS4, WEBTUNNEL)).needsReachabilityCheck)
    }
}
