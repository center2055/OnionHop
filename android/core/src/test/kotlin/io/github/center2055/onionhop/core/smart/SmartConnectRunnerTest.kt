@file:OptIn(ExperimentalCoroutinesApi::class)

package io.github.center2055.onionhop.core.smart

import io.github.center2055.onionhop.core.Attempt
import io.github.center2055.onionhop.core.Bootstrap
import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.core.Transport.DIRECT
import io.github.center2055.onionhop.core.Transport.MEEK
import io.github.center2055.onionhop.core.Transport.OBFS4
import io.github.center2055.onionhop.core.Transport.SNOWFLAKE
import io.github.center2055.onionhop.core.Transport.VANILLA
import io.github.center2055.onionhop.core.Transport.WEBTUNNEL
import io.github.center2055.onionhop.core.smart.SmartConnectResult.Reason
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.FlowCollector
import kotlinx.coroutines.flow.emptyFlow
import kotlinx.coroutines.flow.flow
import kotlinx.coroutines.test.TestCoroutineScheduler
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.advanceUntilIdle
import kotlinx.coroutines.test.currentTime
import kotlinx.coroutines.test.runTest
import kotlinx.coroutines.test.testTimeSource
import kotlinx.coroutines.withTimeout
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.IOException
import kotlin.time.Duration.Companion.seconds

class SmartConnectRunnerTest {
    private val iran = Ladder.forCountry("IR")
    private val tor = FakeTor()
    private val store = FakeStore()
    private val events = mutableListOf<SmartConnectEvent>()
    private var online = true
    private var probe = ReachabilityProbe { 1 }
    private var withoutBridges = emptySet<Transport>()

    private suspend fun TestScope.connect(ladder: Ladder = iran, networkKey: String? = NETWORK): SmartConnectResult =
        runner().connect(ladder, networkKey, events::add)

    private fun TestScope.runner() = SmartConnectRunner(
        attempts = tor,
        probe = { probe.countReachable(it) },
        selectBridges = { if (it in withoutBridges) emptyList() else listOf(bridge(it)) },
        memory = store,
        isOnline = { online },
        nowMillis = { NOW },
        timeSource = testTimeSource,
    )

    private val failures get() = events.filterIsInstance<SmartConnectEvent.AttemptFailed>()

    @Test
    fun `the first way that works wins`() = runTest {
        assertEquals(SmartConnectResult.Connected(WEBTUNNEL), connect())
        assertEquals(listOf(WEBTUNNEL), tor.started)
        assertEquals("Tor keeps running", 0, tor.stops)
        assertEquals(WEBTUNNEL, store.memory.winner(NETWORK, NOW))
    }

    @Test
    fun `events of a successful attempt`() = runTest {
        connect(Ladder.of(listOf(OBFS4)))
        assertEquals(
            listOf(
                SmartConnectEvent.Planned(listOf(OBFS4)),
                SmartConnectEvent.Connecting(OBFS4, 1, 1, NOT_STARTED),
                SmartConnectEvent.Connecting(OBFS4, 1, 1, Bootstrap(100, "done")),
                SmartConnectEvent.CheckingTraffic(OBFS4),
            ),
            events,
        )
    }

    @Test
    fun `the second way works after the first failed`() = runTest {
        tor.on(WEBTUNNEL) { emit(Bootstrap(5, "conn")); awaitCancellation() }
        assertEquals(SmartConnectResult.Connected(SNOWFLAKE), connect())
        assertEquals(listOf(WEBTUNNEL, SNOWFLAKE), tor.started)
        assertEquals(1, tor.stops)
        assertEquals(
            SmartConnectEvent.AttemptFailed(WEBTUNNEL, AttemptFailureCause.TIMED_OUT, Bootstrap(5, "conn"), 45.seconds),
            failures.single(),
        )
        assertEquals(setOf(WEBTUNNEL), store.memory.failed(NETWORK, NOW))
        assertEquals(SNOWFLAKE, store.memory.winner(NETWORK, NOW))
    }

    @Test
    fun `there is a pause after the old Tor is gone`() = runTest {
        tor.stopMillis = 3_000
        tor.on(WEBTUNNEL) { awaitCancellation() }
        connect()
        assertEquals(listOf(0L, 45_000L + 3_000 + 1_000), tor.startTimes)
    }

    /** Without internet behind the Wi-Fi it looks the same, and the next connect would start with a worse way. */
    @Test
    fun `nothing gets through in Iran, and the way that worked before is not forgotten`() = runTest {
        probe = ReachabilityProbe { awaitCancellation() }
        Transport.entries.forEach { tor.on(it) { awaitCancellation() } }
        tor.on(OBFS4) { emit(Bootstrap(10, "conn_done")); awaitCancellation() }
        store.memory = store.memory.withSuccess(NETWORK, OBFS4, NOW)
        assertEquals(SmartConnectResult.Failed(Reason.NOTHING_GOT_THROUGH, OBFS4, 10, ways = 4), connect())
        assertEquals(listOf(OBFS4, WEBTUNNEL, SNOWFLAKE, MEEK), tor.started)
        assertEquals("250 s and three pauses", 253_000, currentTime)
        assertEquals(4, tor.stops)
        assertEquals(emptySet<Transport>(), store.memory.failed(NETWORK, NOW))
        assertEquals(OBFS4, store.memory.winner(NETWORK, NOW))
    }

    @Test
    fun `a failure counts as soon as another way gets through`() = runTest {
        store.memory = store.memory.withSuccess(NETWORK, WEBTUNNEL, NOW)
        tor.on(WEBTUNNEL) { awaitCancellation() }
        tor.on(SNOWFLAKE) { emit(Bootstrap(15, "handshake_done")); awaitCancellation() }
        listOf(OBFS4, MEEK).forEach { tor.on(it) { awaitCancellation() } }
        connect()
        assertEquals(setOf(WEBTUNNEL, SNOWFLAKE, OBFS4, MEEK), store.memory.failed(NETWORK, NOW))
        assertNull(store.memory.winner(NETWORK, NOW))
    }

    @Test
    fun `a way that has just failed does not lead the next ladder, even if it worked before`() = runTest {
        store.memory = store.memory.withSuccess(NETWORK, OBFS4, NOW)
        tor.on(OBFS4) { awaitCancellation() }
        val runner = runner()
        runner.connect(Ladder.of(listOf(OBFS4)), NETWORK, events::add)
        assertEquals(OBFS4, store.memory.winner(NETWORK, NOW))
        assertEquals(SmartConnectResult.Connected(DIRECT), runner.connect(Ladder.forCountry(null), NETWORK, events::add))
        assertEquals(listOf(OBFS4, DIRECT), tor.started)
        assertEquals(setOf(OBFS4), store.memory.failed(NETWORK, NOW))
    }

    @Test
    fun `no route at the start means no internet and blames nothing`() = runTest {
        store.memory = store.memory.withSuccess(NETWORK, DIRECT, NOW)
        val before = store.memory
        probe = ReachabilityProbe { 0 }
        tor.on(DIRECT) { repeat(9) { emit(noRoute(0)); delay(5_000) } }
        assertEquals(SmartConnectResult.NoInternet, connect(Ladder.forCountry(null)))
        assertEquals(listOf(DIRECT), tor.started)
        assertEquals(10_000, currentTime)
        assertEquals(1, tor.stops)
        assertEquals(before, store.memory)
    }

    @Test
    fun `no route to Tor's relays is only a failure where bridges can be reached, as with IPv6 alone`() = runTest {
        probe = ReachabilityProbe { if (it == SNOWFLAKE) 1 else null }
        tor.on(DIRECT) { emit(noRoute(0)); awaitCancellation() }
        tor.on(OBFS4) { emit(noRoute(0)); awaitCancellation() }
        assertEquals(SmartConnectResult.Connected(SNOWFLAKE), connect(Ladder.forCountry(null)))
        assertEquals(listOf(DIRECT, OBFS4, SNOWFLAKE), tor.started)
        assertEquals(setOf(DIRECT, OBFS4), store.memory.failed(NETWORK, NOW))
    }

    @Test
    fun `no route at the end is a failure if a bridge server answers`() = runTest {
        probe = ReachabilityProbe { if (it == SNOWFLAKE) 1 else 0 }
        Transport.entries.forEach { tor.on(it) { awaitCancellation() } }
        tor.on(DIRECT) { emit(noRoute(0)); awaitCancellation() }
        val result = connect(Ladder.forCountry("RU"))
        assertEquals(DIRECT, tor.started.last())
        assertEquals(Reason.NOTHING_GOT_THROUGH, (result as SmartConnectResult.Failed).reason)
    }

    @Test
    fun `a route that comes a moment later is enough`() = runTest {
        tor.on(DIRECT) { emit(noRoute(0)); delay(5_000); emit(Bootstrap(5, "conn")); delay(20_000); emit(Bootstrap(100, "done")) }
        assertEquals(SmartConnectResult.Connected(DIRECT), connect(Ladder.forCountry(null)))
    }

    @Test
    fun `no route to a single relay is only a failure`() = runTest {
        tor.on(DIRECT) { emit(noRoute(5)); awaitCancellation() }
        assertEquals(SmartConnectResult.Connected(OBFS4), connect(Ladder.forCountry(null)))
        assertEquals(30.seconds, failures.single().after)
    }

    @Test
    fun `direct Tor gets its full time as soon as one relay answers`() = runTest {
        tor.on(DIRECT) {
            emit(Bootstrap(5, "conn"))
            delay(29_000)
            emit(Bootstrap(10, "conn_done"))
            delay(55_000)
            emit(Bootstrap(100, "done"))
        }
        assertEquals(SmartConnectResult.Connected(DIRECT), connect(Ladder.forCountry(null)))
    }

    @Test
    fun `a bridge that reports nothing keeps its full time`() = runTest {
        tor.on(SNOWFLAKE) { delay(80_000); emit(Bootstrap(100, "done")) }
        assertEquals(SmartConnectResult.Connected(SNOWFLAKE), connect(Ladder.of(listOf(SNOWFLAKE))))
    }

    @Test
    fun `vanilla bridges without any answer end as early as direct Tor`() = runTest {
        tor.on(VANILLA) { emit(Bootstrap(5, "conn")); awaitCancellation() }
        assertEquals(SmartConnectResult.Failed(Reason.NOTHING_GOT_THROUGH, VANILLA, 5, ways = 1), connect(Ladder.of(listOf(VANILLA))))
        assertEquals(30.seconds, failures.single().after)
    }

    @Test
    fun `an exit country without exits ends the ladder and blames no way`() = runTest {
        tor.lacksExit = true
        tor.on(WEBTUNNEL) { emit(Bootstrap(14, "handshake")); awaitCancellation() }
        tor.on(SNOWFLAKE) { emit(Bootstrap(50, "loading_descriptors")); awaitCancellation() }
        assertEquals(SmartConnectResult.Failed(Reason.NO_EXIT, SNOWFLAKE, 50, ways = 2), connect())
        assertEquals("a way that got nowhere still counts", setOf(WEBTUNNEL), store.memory.failed(NETWORK, NOW))
    }

    @Test
    fun `an exit country is asked about when websites do not load, too`() = runTest {
        tor.lacksExit = true
        tor.traffic = { TrafficResult(0, 6) }
        assertEquals(SmartConnectResult.Failed(Reason.NO_EXIT, WEBTUNNEL, 100, ways = 1), connect())
    }

    @Test
    fun `several attempts of one type count as one way`() = runTest {
        tor.on(OBFS4) { emit(Bootstrap(5, "conn")); awaitCancellation() }
        val result = connect(Ladder.of(listOf(OBFS4, OBFS4, OBFS4)))
        assertEquals(SmartConnectResult.Failed(Reason.NOTHING_GOT_THROUGH, OBFS4, 5, ways = 1), result)
        assertEquals(3, tor.attempts.size)
    }

    @Test
    fun `Tor without traffic is a failure, also on the last step`() = runTest {
        tor.traffic = { TrafficResult(1, 6) }
        val result = connect(Ladder.of(listOf(OBFS4, SNOWFLAKE)))
        assertEquals(SmartConnectResult.Failed(Reason.NOTHING_GOT_THROUGH, OBFS4, 100, ways = 2), result)
        assertTrue(failures.all { it.cause == AttemptFailureCause.NO_TRAFFIC })
        assertEquals(2, tor.stops)
        assertEquals(setOf(OBFS4, SNOWFLAKE), store.memory.failed(NETWORK, NOW))
    }

    @Test
    fun `a traffic check that breaks is a failure`() = runTest {
        tor.traffic = {
            if (tor.started.last() == WEBTUNNEL) withTimeout(10) { awaitCancellation() }
            TrafficResult(2, 3)
        }
        assertEquals(SmartConnectResult.Connected(SNOWFLAKE), connect())
    }

    @Test
    fun `cancelling stops Tor and is never remembered as a failure`() = runTest {
        tor.on(WEBTUNNEL) { emit(Bootstrap(5, "conn")); awaitCancellation() }
        tor.on(SNOWFLAKE) { emit(Bootstrap(50, "loading_descriptors")); awaitCancellation() }
        val connecting = async { connect() }
        delay(60_000)
        assertEquals(listOf(WEBTUNNEL, SNOWFLAKE), tor.started)
        connecting.cancel()
        advanceUntilIdle()
        assertTrue(connecting.isCancelled)
        assertEquals(2, tor.stops)
        assertEquals("only the real timeout", setOf(WEBTUNNEL), store.memory.failed(NETWORK, NOW))
        assertEquals(listOf(WEBTUNNEL), failures.map { it.transport })
    }

    @Test
    fun `cancelling during the traffic check stops Tor`() = runTest {
        tor.traffic = { awaitCancellation() }
        val connecting = async { connect() }
        delay(5_000)
        connecting.cancel()
        advanceUntilIdle()
        assertEquals(1, tor.stops)
        assertEquals(NetworkMemory(), store.memory)
    }

    @Test
    fun `cancelling while a failed Tor is being stopped is not remembered`() = runTest {
        tor.stopMillis = 5_000
        tor.on(WEBTUNNEL) { awaitCancellation() }
        val connecting = async { connect() }
        delay(47_000)
        connecting.cancel()
        advanceUntilIdle()
        assertEquals(1, tor.stops)
        assertEquals(NetworkMemory(), store.memory)
    }

    @Test
    fun `Tor that keeps moving gets more time`() = runTest {
        tor.on(WEBTUNNEL) {
            delay(40_000)
            listOf(15, 30, 50, 75, 100).forEach { emit(Bootstrap(it, "")); delay(45_000) }
        }
        assertEquals(SmartConnectResult.Connected(WEBTUNNEL), connect())
        assertEquals(40_000L + 4 * 45_000, currentTime)
    }

    @Test
    fun `Tor that stalls after its budget has a minute`() = runTest {
        tor.on(WEBTUNNEL) {
            delay(30_000)
            emit(Bootstrap(30, ""))
            delay(10_000)
            emit(Bootstrap(30, ""))
            awaitCancellation()
        }
        connect()
        assertEquals("a repeated percent is no progress", 90.seconds, failures.single().after)
    }

    @Test
    fun `no attempt takes longer than four minutes`() = runTest {
        tor.on(WEBTUNNEL) { (15..99).forEach { emit(Bootstrap(it, "")); delay(10_000) } }
        connect()
        assertEquals(240.seconds, failures.single().after)
    }

    @Test
    fun `an attempt ends at once when Tor exits or cannot start`() = runTest {
        tor.on(WEBTUNNEL) { throw IOException("cannot run") }
        tor.flows[SNOWFLAKE] = emptyFlow()
        tor.on(OBFS4) { withTimeout(10) { awaitCancellation() } }
        tor.on(MEEK) { emit(Bootstrap(2, "conn_done_pt")) }
        assertEquals(SmartConnectResult.Failed(Reason.TOR_STOPPED, MEEK, 2, ways = 4), connect())
        assertEquals(3_010, currentTime)
    }

    @Test
    fun `a wrong clock ends the ladder and blames no transport`() = runTest {
        tor.on(WEBTUNNEL) {
            emit(Bootstrap(14, "handshake", warning = "Clock skew", reason = "CLOCK_SKEW"))
            emit(Bootstrap(14, "handshake"))
            awaitCancellation()
        }
        assertEquals(SmartConnectResult.Failed(Reason.WRONG_CLOCK, WEBTUNNEL, 14, ways = 1), connect())
        assertEquals(NetworkMemory(), store.memory)
    }

    @Test
    fun `a skewed clock does not matter if Tor connects`() = runTest {
        tor.on(WEBTUNNEL) {
            emit(Bootstrap(14, "handshake", reason = "CLOCK_SKEW"))
            emit(Bootstrap(100, "done"))
        }
        assertEquals(SmartConnectResult.Connected(WEBTUNNEL), connect())
    }

    @Test
    fun `without internet nothing is tried`() = runTest {
        online = false
        assertEquals(SmartConnectResult.NoInternet, connect())
        assertTrue(tor.started.isEmpty())
        assertTrue(events.isEmpty())
    }

    @Test
    fun `losing the internet during an attempt blames no transport`() = runTest {
        tor.on(WEBTUNNEL) { online = false; awaitCancellation() }
        assertEquals(SmartConnectResult.NoInternet, connect())
        assertEquals(1, tor.stops)
        assertEquals(NetworkMemory(), store.memory)
    }

    @Test
    fun `transports without bridges are skipped`() = runTest {
        withoutBridges = setOf(WEBTUNNEL)
        connect()
        assertTrue(SmartConnectEvent.Planned(listOf(SNOWFLAKE, OBFS4, MEEK)) in events)
        withoutBridges = Transport.entries.toSet()
        assertEquals(SmartConnectResult.NoBridges, connect())
    }

    @Test
    fun `direct Tor needs no bridges`() = runTest {
        withoutBridges = Transport.entries.toSet()
        assertEquals(SmartConnectResult.Connected(DIRECT), connect(Ladder.forCountry(null)))
        assertEquals(listOf(Attempt(DIRECT, emptyList(), 90_000)), tor.attempts)
    }

    @Test
    fun `an attempt carries its bridges and budget`() = runTest {
        connect(Ladder.of(listOf(SNOWFLAKE)))
        assertEquals(listOf(Attempt(SNOWFLAKE, listOf(bridge(SNOWFLAKE)), 90_000)), tor.attempts)
    }

    @Test
    fun `reachability, failures and winner set the order`() = runTest {
        probe = ReachabilityProbe { if (it == WEBTUNNEL) 0 else 1 }
        store.memory = NetworkMemory().withSuccess(NETWORK, MEEK, NOW).withFailure(NETWORK, SNOWFLAKE, NOW)
        connect()
        assertEquals(
            listOf(
                SmartConnectEvent.CheckingReachability,
                SmartConnectEvent.ReachabilityChecked(mapOf(WEBTUNNEL to 0, SNOWFLAKE to 1, OBFS4 to 1, MEEK to 1)),
                SmartConnectEvent.Planned(listOf(MEEK, OBFS4, WEBTUNNEL, SNOWFLAKE)),
            ),
            events.take(3),
        )
    }

    @Test
    fun `a broken or slow reachability check changes nothing`() = runTest {
        probe = ReachabilityProbe {
            if (it == MEEK) throw IOException("no route")
            withTimeout(100) { awaitCancellation() }
        }
        assertEquals(SmartConnectResult.Connected(WEBTUNNEL), connect())
    }

    @Test
    fun `a chosen transport is not measured first`() = runTest {
        probe = ReachabilityProbe { error("not expected") }
        connect(Ladder.of(listOf(OBFS4, WEBTUNNEL)))
        assertTrue(events.none { it is SmartConnectEvent.CheckingReachability })
    }

    @Test
    fun `an unknown network is not remembered`() = runTest {
        tor.on(WEBTUNNEL) { awaitCancellation() }
        connect(networkKey = null)
        assertEquals(NetworkMemory(), store.memory)
    }

    /** Connects at once unless told otherwise, and fails the test if two Tors overlap. */
    private inner class FakeTor : AttemptRunner {
        val flows = mutableMapOf<Transport, Flow<Bootstrap>>()
        val attempts = mutableListOf<Attempt>()
        val started get() = attempts.map { it.transport }
        val startTimes = mutableListOf<Long>()
        var traffic: suspend () -> TrafficResult = { TrafficResult(2, 3) }
        var lacksExit = false
        var stopMillis = 0L
        var stops = 0
        private var running = false

        fun on(transport: Transport, block: suspend FlowCollector<Bootstrap>.() -> Unit) {
            flows[transport] = flow(block)
        }

        override fun start(attempt: Attempt): Flow<Bootstrap> = flow {
            check(!running) { "the last Tor is still running" }
            running = true
            attempts += attempt
            startTimes += checkNotNull(currentCoroutineContext()[TestCoroutineScheduler]).currentTime
            (flows[attempt.transport] ?: flow { emit(Bootstrap(100, "done")); awaitCancellation() }).collect(::emit)
        }

        override suspend fun measureTraffic(): TrafficResult = traffic()

        override suspend fun lacksExit(): Boolean = lacksExit

        override suspend fun stop() {
            delay(stopMillis)
            running = false
            stops++
        }
    }

    private class FakeStore : NetworkMemoryStore {
        var memory = NetworkMemory()
        override suspend fun read() = memory
        override suspend fun update(change: (NetworkMemory) -> NetworkMemory) {
            memory = change(memory)
        }
    }

    private companion object {
        const val NETWORK = "IR/m:43211"
        const val NOW = 1_798_000_000_000

        fun noRoute(percent: Int) = Bootstrap(percent, "conn", warning = "No route to host", reason = "NOROUTE")

        fun bridge(transport: Transport) =
            BridgeLine("${transport.id} 192.0.2.3:80", transport, "192.0.2.3", 80, null, emptyMap())
    }
}
