package io.github.center2055.onionhop.vpn

import io.github.center2055.onionhop.vpn.TunSession.Result
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.currentTime
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class TunSessionTest {
    private val events = mutableListOf<String>()
    private val engine = FakeEngine(events)
    private val host = FakeHost(events)
    private val tunnel = TunSession(engine) { true }
    private val spec = tunnelSpec(VpnOptions(), "own", lockdown = false)

    @Test
    fun `opening the same tunnel again changes nothing`() = runTest {
        assertEquals(Result.OPEN, tunnel.open(host, spec, 1))
        assertEquals(Result.OPEN, tunnel.open(host, spec, 1))
        assertEquals(listOf("establish 1", "start 1 on 1"), events)
    }

    @Test
    fun `the engine has stopped before the interface is closed`() = runTest {
        tunnel.open(host, spec, 1)
        events.clear()
        tunnel.close()
        tunnel.close()
        assertEquals(listOf("stop", "close 1"), events)
        assertFalse(tunnel.isOpen)
    }

    @Test
    fun `a refused change leaves the old tunnel working`() = runTest {
        tunnel.open(host, spec, 1)
        host.refusal = Established.NoApps
        assertEquals(Result.NO_APPS, tunnel.open(host, spec.copy(lanBypass = true), 1))
        host.refusal = Established.NoPermission
        assertEquals(Result.NO_PERMISSION, tunnel.open(host, spec.copy(lanBypass = true), 1))
        assertTrue(tunnel.isWorking())
        assertEquals(Result.OPEN, tunnel.open(host, spec, 1))
        assertEquals(1, host.specs.size)
    }

    @Test
    fun `a change in progress does not look like a dead engine`() = runTest {
        tunnel.open(host, spec, 1)
        engine.startMillis = 300
        launch { tunnel.open(host, spec, 2) }
        delay(100)
        assertFalse(engine.isRunning)
        assertTrue(tunnel.isWorking())
        assertEquals(300, currentTime)
    }

    @Test
    fun `only a new interface in the place of an old one counts as replaced`() = runTest {
        assertEquals(Result.OPEN, tunnel.open(host, spec, 1))
        assertEquals(Result.REPLACED, tunnel.open(host, spec, 2))
        assertEquals(Result.OPEN, tunnel.open(host, spec, 2))
        engine.isRunning = false
        assertEquals(Result.REPLACED, tunnel.open(host, spec, 2))
        tunnel.close()
        assertEquals(Result.OPEN, tunnel.open(host, spec, 2))
    }

    @Test
    fun `counts on through a replacement and starts over with a new tunnel`() = runTest {
        assertEquals(Traffic.None, tunnel.traffic())
        tunnel.open(host, spec, 1)
        engine.traffic = Traffic(10, 100)
        tunnel.open(host, spec, 2)
        assertEquals(Traffic(10, 100), tunnel.traffic())
        engine.traffic = Traffic(20, 200)
        assertEquals(Traffic(30, 300), tunnel.traffic())
        tunnel.close()
        assertEquals(Traffic.None, tunnel.traffic())
        tunnel.open(host, spec, 1)
        engine.traffic = Traffic(1, 2)
        assertEquals(Traffic(1, 2), tunnel.traffic())
    }

    @Test
    fun `watching over the engine keeps the count right without anybody looking at it`() = runTest {
        tunnel.open(host, spec, 1)
        engine.traffic = Traffic(10, 4_000)
        tunnel.isWorking()
        // Only 32 bits: the engine is at the beginning again.
        engine.traffic = Traffic(20, 300)
        tunnel.isWorking()
        engine.traffic = Traffic(30, 5_000)
        assertEquals(Traffic(30, 9_000), tunnel.traffic())
    }

    @Test
    fun `a replacement is still reported after its caller was cancelled`() = runTest {
        var isShown = true
        val tunnel = TunSession(engine) { isShown }
        tunnel.open(host, spec, 1)
        isShown = false
        val change = launch { tunnel.open(host, spec, 2) }
        delay(100)
        change.cancelAndJoin()
        isShown = true
        assertEquals(Result.REPLACED, tunnel.open(host, spec, 2))
        assertEquals(Result.OPEN, tunnel.open(host, spec, 2))
        assertEquals(2, host.specs.size)
    }

    @Test
    fun `a dead engine keeps the interface, which blocks the apps`() = runTest {
        engine.works = false
        assertEquals(Result.NOT_WORKING, tunnel.open(host, spec, 1))
        assertTrue(tunnel.isOpen)
        assertFalse(tunnel.isWorking())
    }

    @Test
    fun `Android must show the VPN within five seconds`() = runTest {
        val unseen = TunSession(engine) { currentTime > 60_000 }
        assertEquals(Result.NOT_WORKING, unseen.open(host, spec, 1))
        assertEquals(5_000, currentTime)

        val seenLater = TunSession(engine) { currentTime > 6_000 }
        assertEquals(Result.OPEN, seenLater.open(host, spec, 1))
    }
}
