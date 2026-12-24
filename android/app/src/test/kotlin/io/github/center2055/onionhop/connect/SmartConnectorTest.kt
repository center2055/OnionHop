package io.github.center2055.onionhop.connect

import io.github.center2055.onionhop.FailReason
import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.core.Transport.DIRECT
import io.github.center2055.onionhop.core.Transport.MEEK
import io.github.center2055.onionhop.core.Transport.OBFS4
import io.github.center2055.onionhop.core.Transport.SNOWFLAKE
import io.github.center2055.onionhop.core.Transport.VANILLA
import io.github.center2055.onionhop.core.Transport.WEBTUNNEL
import io.github.center2055.onionhop.core.smart.TrafficResult
import io.github.center2055.onionhop.core.tor.TorEvent
import io.github.center2055.onionhop.engine.TorStartException
import io.github.center2055.onionhop.net.LOOPBACK
import io.github.center2055.onionhop.net.NetworkStatus
import io.github.center2055.onionhop.net.SocksPort
import io.github.center2055.onionhop.vpn.ConnectOutcome
import io.github.center2055.onionhop.vpn.ConnectProgress
import io.github.center2055.onionhop.vpn.ConnectRequest
import io.github.center2055.onionhop.vpn.FakeNetworks
import java.io.File
import java.io.IOException
import java.net.ServerSocket
import kotlin.time.Duration.Companion.minutes
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.StandardTestDispatcher
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.After
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder

class SmartConnectorTest {
    @get:Rule val folder = TemporaryFolder()

    private val phone = FakePhone(country = "DE")
    private val networks = FakeNetworks()
    private val memory = FakeNetworkMemory()
    private val progress = mutableListOf<ConnectProgress>()
    private val log = mutableListOf<String>()
    private val socksPort = SocksPort().apply { guard() }
    private val port = socksPort.number.value
    private var engine = FakeTorEngine()
    private var servers = FakeServers()
    private var choices = ConnectChoices()
    private var traffic = TrafficMeter { TrafficResult(answered = 2, asked = 3) }
    private var moat: OverMeek = { BridgeAnswer.Unreachable }
    private var questions = 0
    private val bundled = mutableMapOf(
        "map.json" to "{}",
        "builtin.txt" to snowflake("front.example").raw,
        "obfs4.txt" to obfs4(1).raw,
        "webtunnel.txt" to webtunnel(1).raw,
        "vanilla.txt" to (1..8).map(::vanilla).asText(),
    )

    @After
    fun freePort() = socksPort.release()

    @Before
    fun nothingToRefresh() = File(folder.root, "map.json").writeText("{}")

    private fun TestScope.connector(): SmartConnector {
        val store = BridgeStore(folder.root, 1, bundled::getValue, StandardTestDispatcher(testScheduler))
        return SmartConnector(
            engine, phone, networks, memory, CountryFinder(phone, memory) { null }, store,
            MoatClient(store, log::add) { request ->
                questions++
                moat(request)
            },
            BridgeRefresher(store, { null }, log::add),
            { choices }, log::add, servers, { traffic.measure(it) }, testScheduler.timeSource,
        )
    }

    private suspend fun SmartConnector.connect(tryFirst: Transport? = null, exitCountry: String? = null) =
        connect(ConnectRequest(socksPort, tryFirst, exitCountry), progress::add)

    /** As Tor does, or an app that wants to be taken for Tor. */
    private fun listen() = ServerSocket(port, 1, LOOPBACK)

    private fun onlyWorks(vararg transports: Transport) = FakeTorEngine { it.transport in transports }

    private val allStopped get() = engine.sessions.isNotEmpty() && engine.sessions.all { it.stopped }

    private fun assertFailed(reason: FailReason, outcome: ConnectOutcome) {
        assertEquals(reason, (outcome as ConnectOutcome.Failed).reason)
        assertTrue(engine.sessions.all { it.stopped })
    }

    @Test
    fun `the first way wins`() = runTest {
        val session = (connector().connect() as ConnectOutcome.Ready).session
        assertEquals(DIRECT, session.transport)
        assertEquals(port, session.socksPort)
        assertEquals(listOf(DIRECT), engine.transports)
        assertFalse(engine.sessions.single().stopped)
        assertTrue(progress.last() is ConnectProgress.Checking)
        session.stop()
        assertTrue(allStopped)
    }

    @Test
    fun `goes on until a way works, with one Tor at a time`() = runTest {
        engine = onlyWorks(SNOWFLAKE)
        val session = (connector().connect() as ConnectOutcome.Ready).session
        assertEquals(SNOWFLAKE, session.transport)
        assertEquals(listOf(DIRECT, OBFS4, SNOWFLAKE), engine.transports)
        val last = progress.filterIsInstance<ConnectProgress.Attempting>().last()
        assertEquals(3 to OBFS4, last.attempt to last.lastFailure?.transport)
    }

    @Test
    fun `starts with the way that worked before, once`() = runTest {
        engine = onlyWorks(WEBTUNNEL)
        connector().connect(tryFirst = OBFS4)
        assertEquals(listOf(OBFS4, DIRECT, SNOWFLAKE, WEBTUNNEL), engine.transports)

        engine = onlyWorks(OBFS4)
        connector().connect(tryFirst = OBFS4)
        assertEquals(listOf(OBFS4), engine.transports)
    }

    @Test
    fun `never goes direct where that is dangerous`() = runTest {
        phone.country = "IR"
        engine = onlyWorks()
        assertFailed(FailReason.NOTHING_GOT_THROUGH, connector().connect(tryFirst = DIRECT))
        assertTrue(DIRECT !in engine.transports)
        assertTrue(engine.transports.containsAll(listOf(WEBTUNNEL, SNOWFLAKE, OBFS4)))
    }

    /** Neither as a step nor as the last resort, nor because it worked before, nor because Tor sends some. */
    @Test
    fun `Automatic never uses vanilla bridges`() = runTest {
        bundled["map.json"] = mapJson("tr", vanilla(1), obfs4(1))
        moat = answer(vanilla(50), obfs4(50))
        for (country in listOf("DE", "TR", "RU", "CN", "IR", null)) {
            phone.country = country
            memory.memory = memory.memory.withSuccess(phone.networkKey(country), VANILLA, now())
            engine = onlyWorks(VANILLA)
            assertFailed(FailReason.NOTHING_GOT_THROUGH, connector().connect(tryFirst = VANILLA))
            assertTrue("$country", engine.attempts.none { attempt -> attempt.bridges.any { it.transport == VANILLA } })
            assertTrue("$country", engine.transports.size >= 3 && VANILLA !in engine.transports)
        }
        assertTrue("not even contacted", servers.asked.none { it.startsWith("2.") })
    }

    @Test
    fun `vanilla bridges are used if the user has chosen them`() = runTest {
        servers = FakeServers(alive = setOf(vanilla(3), vanilla(8)))
        choices = ConnectChoices(VANILLA)
        engine = onlyWorks(VANILLA)
        assertTrue(connector().connect() is ConnectOutcome.Ready)
        assertEquals(listOf(VANILLA), engine.transports)
        assertEquals(setOf(vanilla(3), vanilla(8)), engine.attempts.single().bridges.toSet())
    }

    @Test
    fun `after a move to a country that filters Tor, direct comes last`() = runTest {
        phone.country = "RU"
        engine = onlyWorks()
        assertFailed(FailReason.NOTHING_GOT_THROUGH, connector().connect(tryFirst = DIRECT))
        assertEquals(1, engine.transports.count { it == DIRECT })
        assertEquals(DIRECT, engine.transports.last())
    }

    @Test
    fun `cancelling stops Tor while it starts, connects and is checked`() = runTest {
        for (phase in listOf("start", "bootstrap", "check")) {
            var stuck = phase == "bootstrap"
            engine = FakeTorEngine { !stuck }
            engine.startMillis = if (phase == "start") 5_000 else 0
            traffic = TrafficMeter { awaitCancellation() }
            val connector = connector()
            val connecting = launch { connector.connect() }
            advanceTimeBy(1_000)
            assertEquals(phase, 1, engine.attempts.size)
            connecting.cancelAndJoin()
            assertTrue(phase, engine.sessions.all { it.stopped })
            assertEquals("$phase counts as a failure", emptySet<Transport>(), memory.memory.failed("DE/wifi", now()))

            // The next one does not find anything in its way.
            traffic = TrafficMeter { TrafficResult(2, 3) }
            stuck = false
            assertTrue(phase, connector.connect() is ConnectOutcome.Ready)
        }
    }

    @Test
    fun `cancelling while bridges are being tested or asked for`() = runTest {
        phone.country = "IR"
        engine = onlyWorks()
        moat = { awaitCancellation() }
        val connector = connector()
        val connecting = launch { connector.connect() }
        while (questions == 0) delay(1_000)
        connecting.cancelAndJoin()
        assertTrue(allStopped)
    }

    @Test
    fun `takes another port if an app has taken the first one`() = runTest {
        var taken: ServerSocket? = null
        engine.onStart = {
            if (taken == null) {
                taken = listen()
                throw TorStartException.PortInUse(port, emptyList())
            }
        }
        val session = (connector().connect() as ConnectOutcome.Ready).session
        assertEquals(port, engine.ports.first())
        assertNotEquals(port, session.socksPort)
        assertEquals(engine.ports.last(), session.socksPort)
        taken?.close()
    }

    @Test
    fun `the port is free for Tor and guarded after it`() = runTest {
        engine = onlyWorks()
        engine.onStart = { listen().close() }
        connector().connect()
        assertTrue(engine.ports.isNotEmpty())
        assertThrows(IOException::class.java) { listen() }
    }

    @Test
    fun `says that the app file is wrong before trying anything`() = runTest {
        engine.runsHere = false
        assertFailed(FailReason.WRONG_APP_FILE, connector().connect())
        assertTrue(engine.attempts.isEmpty())
    }

    @Test
    fun `says that there are no bridges`() = runTest {
        choices = ConnectChoices(transport = MEEK)
        assertFailed(FailReason.NO_BRIDGES, connector().connect())
        assertTrue(engine.attempts.isEmpty())
    }

    @Test
    fun `waits for a network and does not blame a way for its loss`() = runTest {
        networks.status.value = NetworkStatus.Offline
        val connector = connector()
        val outcome = async { connector.connect() }
        advanceTimeBy(600_000)
        assertTrue(engine.attempts.isEmpty())
        networks.status.value = NetworkStatus.Online(2)
        assertTrue(outcome.await() is ConnectOutcome.Ready)
    }

    @Test
    fun `without a way to the internet it says so after one try and blames no way`() = runTest {
        engine.hasRoute = false
        assertEquals(ConnectOutcome.NoInternet, connector().connect(tryFirst = DIRECT))
        assertEquals(listOf(DIRECT), engine.transports)
        assertTrue(allStopped)
        assertEquals(0, questions)
        assertEquals(emptySet<Transport>(), memory.memory.failed("DE/wifi", now()))
    }

    @Test
    fun `an exit country without exits is named and no way is blamed for it`() = runTest {
        val outcome = connector().connect(tryFirst = OBFS4, exitCountry = "jp")
        assertFailed(FailReason.NO_EXIT, outcome)
        assertEquals(listOf(OBFS4), engine.transports)
        assertEquals(0, questions)
        assertEquals(emptySet<Transport>(), memory.memory.failed("DE/wifi", now()))
        assertTrue(connector().connect(exitCountry = "se") is ConnectOutcome.Ready)
    }

    @Test
    fun `a wrong clock ends it at once, also for the way tried first`() = runTest {
        engine = onlyWorks()
        val connector = connector()
        val outcome = async { connector.connect(tryFirst = OBFS4) }
        runCurrent()
        engine.sessions.single().events.emit(TorEvent.ClockSkew(seconds = -7_200))
        assertFailed(FailReason.WRONG_CLOCK, outcome.await())
        assertEquals(listOf(OBFS4), engine.transports)
        assertEquals(0, questions)
    }

    @Test
    fun `certificates that are not valid today mean a wrong clock`() = runTest {
        phone.country = "IR"
        bundled["builtin.txt"] = snowflake("a.example", "b.example").raw
        servers.frontsHaveWrongDate = true
        engine = onlyWorks()
        assertFailed(FailReason.WRONG_CLOCK, connector().connect())
        assertEquals(0, questions)
    }

    @Test
    fun `asks Tor for bridges at the end and tries only the new ones`() = runTest {
        engine = FakeTorEngine { obfs4(50) in it.bridges }
        moat = answer(obfs4(1), obfs4(50), webtunnel(1))
        val session = (connector().connect() as ConnectOutcome.Ready).session
        assertEquals(OBFS4, session.transport)
        assertEquals(listOf(obfs4(50)), engine.attempts.last().bridges)
        assertEquals(1, questions)
        assertEquals(5, engine.attempts.size)
    }

    @Test
    fun `counts both rounds when the new bridges fail too`() = runTest {
        engine = onlyWorks()
        moat = answer(obfs4(50))
        val failed = connector().connect() as ConnectOutcome.Failed
        assertEquals(FailReason.NOTHING_GOT_THROUGH, failed.reason)
        assertEquals(5, failed.attempts)
        assertEquals(5, failed.furthestPercent)
        assertTrue(allStopped)
    }

    @Test
    fun `gives up without a second round if nothing new came`() = runTest {
        engine = onlyWorks()
        moat = answer(obfs4(1), snowflake("front.example"))
        assertEquals(4, (connector().connect() as ConnectOutcome.Failed).attempts)
        assertEquals(4, engine.attempts.size)
    }

    @Test
    fun `does not ask again and again on the same network`() = runTest {
        engine = onlyWorks()
        moat = answer(obfs4(1))
        val connector = connector()
        repeat(3) { connector.connect() }
        assertEquals(1, questions)
        phone.network = "mobile"
        connector.connect()
        assertEquals(2, questions)
        delay(61.minutes)
        connector.connect()
        assertEquals(3, questions)
    }

    @Test
    fun `a question without an answer is asked again by the next try, but not by a quick one`() = runTest {
        engine = onlyWorks()
        val connector = connector()
        repeat(2) { connector.connect() }
        assertEquals(2, questions)
        // Tor that stops at once makes the ladder short.
        engine.exitsAtOnce = true
        connector.connect()
        assertEquals(2, questions)
    }

    @Test
    fun `a cancelled question does not count`() = runTest {
        phone.country = "IR"
        engine = onlyWorks()
        moat = { awaitCancellation() }
        val connector = connector()
        val connecting = launch { connector.connect() }
        while (questions == 0) delay(1_000)
        connecting.cancelAndJoin()
        moat = answer(obfs4(50))
        engine.works = { obfs4(50) in it.bridges }
        assertTrue(connector.connect() is ConnectOutcome.Ready)
        assertEquals(2, questions)
    }

    @Test
    fun `tries all own bridges, a few at a time`() = runTest {
        val own = (1..20).map(::obfs4)
        choices = ConnectChoices(ownBridges = own + webtunnel(1))
        engine = onlyWorks()
        val failed = connector().connect() as ConnectOutcome.Failed
        assertEquals(listOf(OBFS4, WEBTUNNEL, OBFS4, OBFS4, OBFS4), engine.transports)
        assertEquals((own + webtunnel(1)).toSet(), engine.attempts.flatMap { it.bridges }.toSet())
        assertTrue(engine.attempts.all { it.bridges.size <= 6 })
        assertEquals("two kinds of bridges", 2, failed.attempts)
    }

    @Test
    fun `own vanilla bridges come after those that hide Tor`() = runTest {
        val own = listOf(vanilla(41), vanilla(42)) + (1..8).map(::obfs4) + webtunnel(1)
        choices = ConnectChoices(ownBridges = own)
        engine = onlyWorks()
        memory.memory = memory.memory.withSuccess(phone.networkKey("DE"), VANILLA, now())
        assertFailed(FailReason.NOTHING_GOT_THROUGH, connector().connect(tryFirst = VANILLA))
        assertEquals(listOf(OBFS4, WEBTUNNEL, OBFS4, VANILLA), engine.transports)
        assertEquals(setOf(vanilla(41), vanilla(42)), engine.attempts.last().bridges.toSet())
    }

    /** What failed is remembered for each kind of bridge, not for each bridge. */
    @Test
    fun `a new bridge that hides Tor goes before the vanilla one that worked`() = runTest {
        choices = ConnectChoices(ownBridges = listOf(obfs4(1), vanilla(41)))
        engine = onlyWorks(VANILLA)
        assertTrue(connector().connect() is ConnectOutcome.Ready)
        assertEquals(listOf(OBFS4, VANILLA), engine.transports)

        choices = ConnectChoices(ownBridges = listOf(obfs4(1), vanilla(41), obfs4(2)))
        engine = FakeTorEngine { it.transport == VANILLA || obfs4(2) in it.bridges }
        assertTrue(connector().connect(tryFirst = VANILLA) is ConnectOutcome.Ready)
        assertEquals(listOf(OBFS4), engine.transports)
    }

    @Test
    fun `leaves out silent bridges of a chosen type`() = runTest {
        bundled["obfs4.txt"] = (1..8).map(::obfs4).asText()
        servers = FakeServers(alive = setOf(obfs4(3), obfs4(8)))
        choices = ConnectChoices(OBFS4)
        connector().connect()
        assertEquals(setOf(obfs4(3), obfs4(8)), engine.attempts.single().bridges.toSet())
    }

    @Test
    fun `does not ask if the user has chosen the way`() = runTest {
        engine = onlyWorks()
        for (chosen in listOf(ConnectChoices(OBFS4), ConnectChoices(ownBridges = listOf(obfs4(7))))) {
            choices = chosen
            assertFailed(FailReason.NOTHING_GOT_THROUGH, connector().connect())
        }
        assertEquals(0, questions)
        assertEquals(listOf(obfs4(7)), engine.attempts.last().bridges)
    }

    @Test
    fun `leaves out dead fronts for a chosen way`() = runTest {
        bundled["builtin.txt"] = snowflake("dead.example", "alive.example").raw
        servers = FakeServers(aliveFronts = setOf("alive.example"))
        choices = ConnectChoices(SNOWFLAKE)
        connector().connect()
        assertEquals(listOf(snowflake("alive.example")), engine.attempts.single().bridges)
    }

    private fun answer(vararg lines: BridgeLine): OverMeek =
        { BridgeAnswer.Received(lines.toList()) }

    private fun now() = System.currentTimeMillis()
}
