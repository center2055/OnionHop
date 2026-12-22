package io.github.center2055.onionhop.connect

import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.core.smart.TrafficResult
import io.github.center2055.onionhop.core.tor.TorEvent
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class CheckedTorSessionTest {
    private val tor = FakeTorSession()
    private var checks = 0
    private var trafficCheck: suspend () -> Boolean = { true }

    private fun session(upkeep: suspend () -> Unit = {}) = CheckedTorSession(
        tor, Transport.OBFS4, socksPort = 40_000,
        traffic = {
            checks++
            TrafficResult(answered = if (trafficCheck()) 2 else 0, asked = 6)
        },
        upkeep,
    )

    private fun TestScope.waiting(session: CheckedTorSession = session()) =
        launch { session.awaitEnd() }.also { runCurrent() }

    private suspend fun loseCircuits() = tor.events.emit(TorEvent.CircuitNotEstablished("CLOCK_JUMPED"))

    @Test
    fun `ends with Tor, and the upkeep ends too`() = runTest {
        var kept = false
        val ended = waiting(session {
            kept = true
            try {
                awaitCancellation()
            } finally {
                kept = false
            }
        })
        assertTrue(kept)
        tor.die()
        runCurrent()
        assertTrue(ended.isCompleted)
        assertFalse(kept)
    }

    @Test
    fun `goes on when the upkeep is done`() = runTest {
        val ended = waiting()
        advanceTimeBy(60_000)
        assertFalse(ended.isCompleted)
        ended.cancel()
    }

    @Test
    fun `leaves Tor time to find new circuits`() = runTest {
        val ended = waiting()
        loseCircuits()
        advanceTimeBy(19_000)
        tor.events.emit(TorEvent.CircuitEstablished)
        advanceTimeBy(60_000)
        assertFalse(ended.isCompleted)
        assertEquals(0, checks)
        ended.cancel()
    }

    @Test
    fun `ends if nothing loads any more`() = runTest {
        trafficCheck = { false }
        val ended = waiting()
        tor.events.emit(TorEvent.NetworkLiveness(up = false))
        advanceTimeBy(21_000)
        assertTrue(ended.isCompleted)
    }

    /** Tor reports a loss only once, so missing it would leave a dead connection on the screen as "Connected". */
    @Test
    fun `does not miss a loss during the check`() = runTest {
        val checkEnds = CompletableDeferred<Unit>()
        trafficCheck = {
            if (checks == 1) checkEnds.await()
            checks == 1
        }
        val ended = waiting()
        loseCircuits()
        advanceTimeBy(21_000)
        assertEquals(1, checks)
        loseCircuits()
        checkEnds.complete(Unit)
        advanceTimeBy(21_000)
        assertEquals(2, checks)
        assertTrue(ended.isCompleted)
    }

    @Test
    fun `answers quietly when Tor has just ended`() = runTest {
        assertNull(session().countryOf("192.0.2.1"))
    }
}
