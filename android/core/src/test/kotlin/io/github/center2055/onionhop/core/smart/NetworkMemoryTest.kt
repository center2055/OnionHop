package io.github.center2055.onionhop.core.smart

import io.github.center2055.onionhop.core.Transport.OBFS4
import io.github.center2055.onionhop.core.Transport.SNOWFLAKE
import io.github.center2055.onionhop.core.Transport.WEBTUNNEL
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertSame
import org.junit.Assert.assertTrue
import org.junit.Test
import kotlin.time.Duration.Companion.days
import kotlin.time.Duration.Companion.hours

class NetworkMemoryTest {
    private val empty = NetworkMemory()

    @Test
    fun `a success is recalled after a restart`() {
        val memory = NetworkMemory.fromJson(empty.withSuccess(HOME, SNOWFLAKE, NOW).toJson())
        assertEquals(SNOWFLAKE, memory.winner(HOME, NOW))
        assertNull(memory.winner(MOBILE, NOW))
    }

    @Test
    fun `failures belong to one network and end with a success of that transport`() {
        val memory = empty
            .withFailure(HOME, WEBTUNNEL, NOW)
            .withFailure(HOME, OBFS4, NOW)
            .withFailure(MOBILE, SNOWFLAKE, NOW)
        assertEquals(setOf(WEBTUNNEL, OBFS4), memory.failed(HOME, NOW))
        assertEquals(setOf(SNOWFLAKE), memory.failed(MOBILE, NOW))
        assertEquals(setOf(WEBTUNNEL), memory.withSuccess(HOME, OBFS4, NOW).failed(HOME, NOW))
    }

    @Test
    fun `a winner that fails is forgotten, also after a restart`() {
        val memory = empty.withSuccess(HOME, SNOWFLAKE, NOW)
        assertNull(NetworkMemory.fromJson(memory.withFailure(HOME, SNOWFLAKE, NOW).toJson()).winner(HOME, NOW))
        assertEquals(SNOWFLAKE, memory.withFailure(HOME, OBFS4, NOW).winner(HOME, NOW))
        assertEquals(SNOWFLAKE, memory.withFailure(MOBILE, SNOWFLAKE, NOW).winner(HOME, NOW))
    }

    @Test
    fun `entries expire`() {
        val memory = empty
            .withFailure(HOME, OBFS4, NOW)
            .withSuccess(HOME, SNOWFLAKE, NOW)
            .withCountry("ir", NOW)
        val failureEnd = NOW + 48.hours.inWholeMilliseconds
        assertEquals(setOf(OBFS4), memory.failed(HOME, failureEnd))
        assertTrue(memory.failed(HOME, failureEnd + SECOND).isEmpty())
        val winnerEnd = NOW + 14.days.inWholeMilliseconds
        assertEquals(SNOWFLAKE, memory.winner(HOME, winnerEnd))
        assertNull(memory.winner(HOME, winnerEnd + SECOND))
        val countryEnd = NOW + 30.days.inWholeMilliseconds
        assertEquals("IR", memory.country(countryEnd))
        assertNull(memory.country(countryEnd + SECOND))
    }

    @Test
    fun `entries written while the clock was ahead do not count`() {
        val memory = empty.withSuccess(HOME, SNOWFLAKE, NOW + 1.days.inWholeMilliseconds)
        assertNull(memory.winner(HOME, NOW))
    }

    @Test
    fun `the oldest entries make room`() {
        val winners = (1..65).fold(empty) { memory, i -> memory.withSuccess("net$i", SNOWFLAKE, NOW + i) }
        assertNull(winners.winner("net1", NOW + 65))
        assertEquals(SNOWFLAKE, winners.winner("net2", NOW + 65))
        assertEquals(SNOWFLAKE, winners.winner("net65", NOW + 65))
        val failures = (1..257).fold(empty) { memory, i -> memory.withFailure("net$i", OBFS4, NOW + i) }
        assertTrue(failures.failed("net1", NOW + 257).isEmpty())
        assertEquals(setOf(OBFS4), failures.failed("net2", NOW + 257))
    }

    @Test
    fun `an unknown network is not remembered`() {
        assertSame(empty, empty.withSuccess(null, SNOWFLAKE, NOW))
        assertSame(empty, empty.withFailure(null, SNOWFLAKE, NOW))
        assertNull(empty.withSuccess(HOME, SNOWFLAKE, NOW).winner(null, NOW))
    }

    @Test
    fun `an unknown country does not replace the known one`() {
        val memory = empty.withCountry("IR", NOW)
        assertSame(memory, memory.withCountry(null, NOW))
        assertSame(memory, memory.withCountry("", NOW))
    }

    @Test
    fun `a damaged file is an empty memory`() {
        val unknownTransport = """{"winners":[{"network":"a","transport":"X","atMillis":1}]}"""
        listOf("", "{", "[]", "null", """{"winners":5}""", unknownTransport)
            .forEach { assertEquals(it, empty, NetworkMemory.fromJson(it)) }
    }

    private companion object {
        const val HOME = "IR/gw:192.168.8.1"
        const val MOBILE = "IR/m:43211"
        const val NOW = 1_798_000_000_000
        const val SECOND = 1000L
    }
}
