package io.github.center2055.onionhop.connect

import io.github.center2055.onionhop.net.NetworkStatus
import io.github.center2055.onionhop.net.NetworkStatus.Offline
import io.github.center2055.onionhop.net.NetworkStatus.Online
import io.github.center2055.onionhop.vpn.FakeNetworks
import kotlinx.coroutines.delay
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class ScanRunnerTest {
    private val networks = FakeNetworks()
    private val log = mutableListOf<String>()
    private val ended = mutableListOf<ScanState>()
    private val bridges = (1..20).map(::obfs4)

    /** The higher the number of a bridge, the faster it answers. Without a network every contact fails at once. */
    private inner class Servers(private val alive: Set<Int>) : ServerCheck by FakeServers() {
        val asked = mutableListOf<Int>()

        override suspend fun connects(host: String, port: Int): Long? {
            val number = host.split('.')[1].toInt()
            asked += number
            if (networks.status.value == Offline) return null
            delay(1_000)
            return if (number in alive) 1_000L - number else null
        }
    }

    private fun TestScope.runner(servers: ServerCheck) =
        ScanRunner(servers, networks, backgroundScope, log::add, ended::add)

    @Test
    fun `shows the answers live and the fastest first`() = runTest {
        val runner = runner(Servers(alive = setOf(2, 5, 12)))
        assertEquals(ScanState(), runner.state.value)
        runner.start { bridges }
        advanceTimeBy(1_500)
        assertTrue(runner.state.value.isRunning)
        assertEquals(20, runner.state.value.total)
        assertEquals(8, runner.state.value.results.size)
        assertEquals(listOf(obfs4(5), obfs4(2)), runner.state.value.answers.map { it.bridge })

        advanceTimeBy(5_000)
        assertEquals(ScanPhase.DONE, runner.state.value.phase)
        assertEquals(listOf(obfs4(12), obfs4(5), obfs4(2)), runner.state.value.answers.map { it.bridge })
        assertEquals(listOf(runner.state.value), ended)
        assertEquals(listOf("Checked 20 of 20 bridges, 3 answered: DONE"), log)
    }

    @Test
    fun `bridges without a time come last`() {
        val state = ScanState(
            results = listOf(CheckedBridge(snowflake("a.example"), true), CheckedBridge(obfs4(1), true, 900)),
        )
        assertEquals(listOf(obfs4(1), snowflake("a.example")), state.answers.map { it.bridge })
    }

    @Test
    fun `stops at once and keeps what it has`() = runTest {
        val servers = Servers(alive = setOf(1))
        val runner = runner(servers)
        runner.start { bridges }
        advanceTimeBy(1_500)
        runner.stop()
        runner.stop()
        val stopped = runner.state.value
        assertEquals(ScanPhase.STOPPED, stopped.phase)
        assertEquals(8, stopped.reliable.size)
        val asked = servers.asked.size
        advanceTimeBy(60_000)
        assertEquals(asked, servers.asked.size)
        assertEquals(stopped, runner.state.value)
        assertEquals(listOf(stopped), ended)
    }

    @Test
    fun `can be stopped before it knows the bridges, and started again`() = runTest {
        val servers = Servers(alive = setOf(1))
        val runner = runner(servers)
        runner.start {
            delay(1_000)
            bridges
        }
        advanceTimeBy(500)
        runner.stop()
        assertEquals("not 0 of 0", ScanState(), runner.state.value)
        advanceTimeBy(5_000)
        assertEquals(emptyList<Int>(), servers.asked)
        assertEquals(emptyList<ScanState>(), ended)

        runner.start { listOf(obfs4(1)) }
        runner.start { bridges }
        advanceTimeBy(5_000)
        assertEquals("only one at a time", listOf(1), servers.asked)
        assertEquals(ScanPhase.DONE, runner.state.value.phase)
    }

    @Test
    fun `asks nobody without a network`() = runTest {
        for ((network, phase) in listOf(Offline to ScanPhase.OFFLINE, Online(1, captivePortal = true) to ScanPhase.SIGN_IN)) {
            networks.status.value = network
            val servers = Servers(alive = setOf(1))
            val runner = runner(servers)
            runner.start { bridges }
            advanceTimeBy(5_000)
            assertEquals(phase, runner.state.value.phase)
            assertEquals(emptyList<Int>(), servers.asked)
        }
    }

    @Test
    fun `waits a moment for the first word about the network`() = runTest {
        networks.status.value = Offline
        val runner = runner(Servers(alive = setOf(1)))
        runner.start { listOf(obfs4(1)) }
        advanceTimeBy(500)
        networks.status.value = Online(1)
        advanceTimeBy(5_000)
        assertEquals(ScanPhase.DONE, runner.state.value.phase)
    }

    /** A censor that answers Android's internet test itself looks like a sign-in page. */
    @Test
    fun `scans behind a sign-in page if the user wants that`() = runTest {
        networks.status.value = Online(1, captivePortal = true)
        for ((alive, phase) in listOf(setOf(1) to ScanPhase.DONE, emptySet<Int>() to ScanPhase.SIGN_IN)) {
            val runner = runner(Servers(alive))
            runner.start(ignoresSignIn = true) { bridges }
            advanceTimeBy(5_000)
            assertEquals(phase, runner.state.value.phase)
            assertEquals(20, runner.state.value.results.size)
            assertEquals(if (phase == ScanPhase.DONE) 20 else 0, runner.state.value.reliable.size)
            assertEquals("the user has to hear it", alive.isEmpty(), runner.state.value.foundNothing)
        }
    }

    @Test
    fun `does not blame the bridges when the network is gone`() = runTest {
        for ((next, phase) in listOf<Pair<NetworkStatus, ScanPhase>>(Offline to ScanPhase.OFFLINE, Online(2) to ScanPhase.NETWORK_CHANGED)) {
            networks.status.value = Online(1)
            val runner = runner(Servers(alive = setOf(1)))
            runner.start { bridges }
            advanceTimeBy(1_500)
            networks.status.value = next
            advanceTimeBy(5_000)
            val state = runner.state.value
            assertEquals(phase, state.phase)
            assertEquals(listOf(obfs4(1)), state.reliable.map { it.bridge })
            assertFalse(state.isRunning)
        }
    }

    @Test
    fun `goes on over a short gap and when Android finds the sign-in page later`() = runTest {
        val runner = runner(Servers(alive = setOf(1)))
        runner.start { bridges }
        runCurrent()
        networks.status.value = Online(1, captivePortal = true)
        advanceTimeBy(5_000)
        assertEquals(ScanPhase.DONE, runner.state.value.phase)
        assertEquals(20, runner.state.value.results.size)
    }

    @Test
    fun `asks to sign in first if Android finds the page during a scan without answers`() = runTest {
        val runner = runner(Servers(alive = emptySet()))
        runner.start { bridges }
        runCurrent()
        networks.status.value = Online(1, captivePortal = true)
        advanceTimeBy(5_000)
        assertEquals(ScanPhase.SIGN_IN, runner.state.value.phase)
        assertFalse(runner.state.value.foundNothing)
    }
}
