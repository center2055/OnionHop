package io.github.center2055.onionhop.log

import java.time.Instant
import org.junit.Assert.assertEquals
import org.junit.Test

class LogBookTest {
    private var seconds = 0L
    private val book = LogBook(capacity = 3) { Instant.ofEpochSecond(seconds++) }

    @Test
    fun `keeps the newest lines in order and with their time`() {
        repeat(5) { book.add("Line $it") }
        assertEquals(
            listOf(2L to "Line 2", 3L to "Line 3", 4L to "Line 4"),
            book.lines.value.map { it.time.epochSecond to it.text },
        )
    }

    @Test
    fun `lets no address in`() {
        val line = book.add("Connecting to 192.0.2.7:443")
        assertEquals("Connecting to [ip]", line.text)
        assertEquals(listOf(line), book.lines.value)
    }

    @Test
    fun `can be cleared`() {
        book.add("Line")
        book.clear()
        assertEquals(emptyList<LogLine>(), book.lines.value)
    }

    @Test
    fun `loses no line when several threads write`() {
        val book = LogBook(capacity = 4_000)
        val threads = List(4) { Thread { repeat(1_000) { book.add("Line") } } }
        threads.forEach(Thread::start)
        threads.forEach(Thread::join)
        assertEquals(4_000, book.lines.value.size)
    }
}
