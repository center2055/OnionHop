package io.github.center2055.onionhop.core.bridge

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Test

class CheckMemoryTest {
    private val first = valid(obfs4("192.0.2.1:443"))
    private val second = valid(webtunnel("192.0.2.2:443", "https://example.com/path"))
    private val good = LastCheck(atMillis = 1_000, answered = true, millis = 45)
    private val bad = LastCheck(atMillis = 2_000, answered = false)
    private val memory = CheckMemory().with(mapOf(first to good, second to bad))

    @Test
    fun `knows the last check of each bridge, also after a restart`() {
        for (known in listOf(memory, CheckMemory.fromJson(memory.toJson()))) {
            assertEquals(good, known.of(first))
            assertEquals(bad, known.of(second))
            assertNull(known.of(valid(obfs4("192.0.2.3:443"))))
        }
        assertEquals(bad, memory.with(mapOf(first to bad)).of(first))
    }

    @Test
    fun `knows a webtunnel bridge by its website`() {
        assertEquals(bad, memory.of(valid(webtunnel("192.0.2.9:443", "https://example.com/path"))))
    }

    @Test
    fun `forgets deleted bridges`() {
        val rest = memory.onlyFor(listOf(second))
        assertNull(rest.of(first))
        assertEquals(bad, rest.of(second))
        assertEquals(CheckMemory(), memory.onlyFor(emptyList()))
    }

    @Test
    fun `says nothing about the bridges in its file`() {
        val json = memory.toJson()
        for (secret in listOf("192.0.2", FINGERPRINT, "example.com", "obfs4", CERT)) assertFalse(secret, secret in json)
    }

    @Test
    fun `a damaged file means no results`() {
        val whole = memory.toJson()
        val damaged = listOf("", "null", "[]", "\u0000\u0000", whole.dropLast(3), whole.replace("1000", "\"x\""), "{\"entries\":{\"a\":{}}}")
        for (text in damaged) assertEquals(text, CheckMemory(), CheckMemory.fromJson(text))
        assertEquals(CheckMemory(), CheckMemory.fromJson("{\"later\":1}"))
    }
}
