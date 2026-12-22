package io.github.center2055.onionhop.core.smart

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test
import java.time.Instant
import kotlin.time.Duration.Companion.hours
import kotlin.time.Duration.Companion.minutes

class ClockCheckTest {
    private val date = "Tue, 22 Dec 2026 21:20:01 GMT"
    private val serverMillis = Instant.parse("2026-12-22T21:20:01Z").toEpochMilli()

    @Test
    fun `a wrong clock is reported with its direction`() {
        assertEquals(3.hours, clockError(date, null, serverMillis + 3.hours.inWholeMilliseconds))
        assertEquals(-1.hours, clockError(date, null, serverMillis - 1.hours.inWholeMilliseconds))
    }

    @Test
    fun `a small error is fine`() {
        assertNull(clockError(date, null, serverMillis))
        assertNull(clockError(date, null, serverMillis + 50.minutes.inWholeMilliseconds))
    }

    @Test
    fun `an old answer from a cache is not a wrong clock`() {
        val now = serverMillis + 5.hours.inWholeMilliseconds
        assertNull(clockError(date, "18000", now))
        assertEquals(5.hours, clockError(date, "x", now))
    }

    @Test
    fun `without a readable date nothing is said`() {
        listOf(null, "", "yesterday", "Mon, 22 Dec 2026 21:20:01 GMT").forEach {
            assertNull(it, clockError(it, null, 0))
        }
    }
}
