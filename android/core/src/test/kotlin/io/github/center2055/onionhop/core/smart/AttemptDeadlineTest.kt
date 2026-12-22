package io.github.center2055.onionhop.core.smart

import io.github.center2055.onionhop.core.Bootstrap
import org.junit.Assert.assertEquals
import org.junit.Test
import kotlin.time.Duration.Companion.seconds

class AttemptDeadlineTest {
    /** Whether an attempt with a budget of 45 s goes on. */
    private fun goesOn(elapsed: Double, percent: Int, sinceProgress: Double): Boolean {
        val progressAt = elapsed.seconds - sinceProgress.seconds
        return elapsed.seconds < attemptEndsAt(45.seconds, percent, progressAt)
    }

    @Test
    fun `deadline table`() {
        val goesOn = listOf(
            Triple(30.0, 0, 30.0) to true,
            Triple(44.9, 0, 44.0) to true,
            Triple(45.0, 10, 2.0) to false,
            Triple(45.0, 14, 1.0) to false,
            Triple(45.0, 15, 59.9) to true,
            Triple(45.0, 15, 60.0) to false,
            Triple(50.0, 50, 20.0) to true,
            Triple(90.0, 50, 61.0) to false,
            Triple(180.0, 80, 59.0) to true,
            Triple(239.9, 95, 1.0) to true,
            Triple(240.0, 95, 1.0) to false,
        )
        goesOn.forEach { (input, expected) ->
            val (elapsed, percent, sinceProgress) = input
            assertEquals("$input", expected, goesOn(elapsed, percent, sinceProgress))
        }
    }

    @Test
    fun `timeout text`() {
        val expected = mapOf(
            Bootstrap(0, "") to "Timed out at 0%: nothing answered.",
            Bootstrap(0, "starting", "Starting") to "Timed out at 0% (Starting): nothing answered.",
            Bootstrap(2, "conn_done_pt", "Connected to pluggable transport") to
                "Timed out at 2% (Connected to pluggable transport): the transport program did not get going.",
            Bootstrap(5, "conn", "Connecting to a relay.") to
                "Timed out at 5% (Connecting to a relay): no connection to a bridge or relay got through.",
            Bootstrap(14, "handshake", "Handshaking with a relay") to
                "Timed out at 14% (Handshaking with a relay): " +
                "a connection was made, but the handshake through it did not finish.",
            Bootstrap(50, "loading_descriptors", "Loading relay descriptors") to
                "Timed out at 50% (Loading relay descriptors): " +
                "the route works, but the download through it stalled.",
        )
        expected.forEach { (last, text) -> assertEquals(text, describeTimeout(last)) }
    }
}
