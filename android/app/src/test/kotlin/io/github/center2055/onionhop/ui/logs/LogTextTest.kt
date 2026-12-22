package io.github.center2055.onionhop.ui.logs

import io.github.center2055.onionhop.log.LogLine
import java.time.Instant
import java.time.ZoneOffset
import org.junit.Assert.assertEquals
import org.junit.Test

class LogTextTest {
    private val lines = List(3) { LogLine(Instant.ofEpochSecond(3_600L + it), "Line $it") }

    private fun text(maxCharacters: Int) = logText(lines, ZoneOffset.UTC, "Header", maxCharacters)

    @Test
    fun `has every line with its time`() {
        assertEquals("Header\n01:00:00 Line 0\n01:00:01 Line 1\n01:00:02 Line 2", text(maxCharacters = 1_000))
    }

    @Test
    fun `leaves out the oldest lines if there is no room for all`() {
        val expected = "Header\n01:00:01 Line 1\n01:00:02 Line 2"
        assertEquals(expected, text(maxCharacters = expected.length))
        assertEquals("Header\n01:00:02 Line 2", text(maxCharacters = expected.length - 1))
    }
}
