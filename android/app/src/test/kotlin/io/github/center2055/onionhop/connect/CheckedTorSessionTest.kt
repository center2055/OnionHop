package io.github.center2055.onionhop.connect

import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.core.smart.TrafficResult
import io.github.center2055.onionhop.core.tor.Circuit
import io.github.center2055.onionhop.core.tor.TorEvent
import io.github.center2055.onionhop.engine.RouteHop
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
        advanceTimeBy(141_000)
        assertEquals(2, checks)
        assertTrue(ended.isCompleted)
    }

    /** A blocked bridge: Tor goes on trying and never says that it has lost anything. */
    @Test
    fun `ends if circuits only fail`() = runTest {
        trafficCheck = { false }
        val ended = waiting()
        repeat(3) { tor.events.emit(circuit("FAILED")) }
        advanceTimeBy(21_000)
        assertTrue(ended.isCompleted)
    }

    @Test
    fun `ends if apps send and nothing comes back`() = runTest {
        trafficCheck = { false }
        val ended = waiting()
        repeat(40) { second -> pass(read = 0, written = if (second % 5 == 0) 543 else 0) }
        advanceTimeBy(2_000)
        assertTrue(ended.isCompleted)
    }

    @Test
    fun `an idle or busy connection is never checked`() = runTest {
        val ended = waiting()
        repeat(600) { pass(read = 0, written = 0) }
        repeat(600) { second -> pass(read = if (second % 15 == 0) 543 else 0, written = 543) }
        pass(read = 543, written = 0)
        // Now and then Tor closes an old circuit, and nobody answers that.
        repeat(600) { second -> pass(read = 0, written = if (second % 60 == 0) 2_172 else 0) }
        // On every network Tor gives up some slow circuits.
        repeat(20) {
            repeat(2) { tor.events.emit(circuit("FAILED")) }
            tor.events.emit(circuit("BUILT"))
            advanceTimeBy(30_000)
        }
        assertEquals(0, checks)
        assertFalse(ended.isCompleted)
        ended.cancel()
    }

    @Test
    fun `trouble that never ends is checked with pauses`() = runTest {
        val ended = waiting()
        repeat(600) { pass(read = 0, written = 543) }
        assertEquals("in ten minutes", 5, checks)
        assertFalse(ended.isCompleted)
        ended.cancel()
    }

    @Test
    fun `ends if Tor cannot build circuits after the exit country was changed`() = runTest {
        trafficCheck = { false }
        val ended = waiting()
        tor.events.emit(TorEvent.NotEnoughDirInfo)
        advanceTimeBy(21_000)
        assertTrue(ended.isCompleted)
    }

    private fun circuit(status: String): TorEvent {
        val path = ('A'..'C').joinToString(",") { "\$" + it.toString().repeat(40) }
        return TorEvent.CircuitChanged(checkNotNull(Circuit.parse("7 $status $path PURPOSE=GENERAL")))
    }

    /** One second in which Tor moves this much. */
    private suspend fun TestScope.pass(read: Long, written: Long) {
        tor.events.emit(TorEvent.Bandwidth(read, written))
        advanceTimeBy(1_000)
    }

    @Test
    fun `answers quietly when Tor has just ended`() = runTest {
        assertNull(session().countryOf("192.0.2.1"))
        assertEquals(emptyList<RouteHop>(), session().routeFrom("192.0.2.1", session().circuitsTo("example.org:443")))
    }
}
