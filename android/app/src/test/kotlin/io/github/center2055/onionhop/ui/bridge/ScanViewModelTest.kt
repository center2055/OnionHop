package io.github.center2055.onionhop.ui.bridge

import io.github.center2055.onionhop.connect.BridgeRefresher
import io.github.center2055.onionhop.connect.BridgeStore
import io.github.center2055.onionhop.connect.FakeServers
import io.github.center2055.onionhop.connect.FakeWeb
import io.github.center2055.onionhop.connect.LastChecks
import io.github.center2055.onionhop.connect.RefreshResult
import io.github.center2055.onionhop.connect.RefreshState
import io.github.center2055.onionhop.connect.ScanPhase
import io.github.center2055.onionhop.connect.TextFile
import io.github.center2055.onionhop.connect.asText
import io.github.center2055.onionhop.connect.mapJson
import io.github.center2055.onionhop.connect.obfs4
import io.github.center2055.onionhop.connect.snowflake
import io.github.center2055.onionhop.connect.vanilla
import io.github.center2055.onionhop.connect.webtunnel
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.core.map.Collector
import io.github.center2055.onionhop.core.map.Moat
import io.github.center2055.onionhop.net.NetworkStatus
import io.github.center2055.onionhop.vpn.FakeNetworks
import java.io.File
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.StandardTestDispatcher
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import kotlinx.coroutines.test.setMain
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder

/** The view models of both screens that check bridges. */
@OptIn(ExperimentalCoroutinesApi::class)
class ScanViewModelTest {
    @get:Rule val folder = TemporaryFolder()

    private val dispatcher = StandardTestDispatcher()
    private val networks = FakeNetworks()
    private val obfs4 = (1..40).map(::obfs4)
    private val webtunnel = (1..40).map(::webtunnel)
    private val vanilla = (1..40).map(::vanilla)
    private val bundled = mapOf(
        "map.json" to mapJson("ir", obfs4(50)),
        "builtin.txt" to snowflake("front.example").raw,
        "obfs4.txt" to obfs4.asText(),
        "webtunnel.txt" to webtunnel.asText(),
        "vanilla.txt" to vanilla.asText(),
    )
    private val store by lazy { BridgeStore(File(folder.root, "bridges"), 1, bundled::getValue, dispatcher) }
    private val refresher by lazy { BridgeRefresher(store, { null }, log = {}) }

    @Before
    fun useTestTime() = Dispatchers.setMain(dispatcher)

    @After
    fun useRealTime() = Dispatchers.resetMain()

    private fun scanModel(servers: FakeServers) = ScanViewModel(store, refresher, { "IR" }, servers, networks, log = {})

    private fun TestScope.ownModel(servers: FakeServers): Pair<OwnBridgesViewModel, LastChecks> {
        val lastChecks = LastChecks(TextFile(File(folder.root, "checks.json"), dispatcher), backgroundScope)
        return OwnBridgesViewModel(lastChecks, servers, networks, log = {}) to lastChecks
    }

    @Test
    fun `nothing is asked before the user starts`() = runTest(dispatcher) {
        val servers = FakeServers()
        scanModel(servers)
        ownModel(servers)
        advanceTimeBy(60_000)
        assertEquals(emptyList<String>(), servers.asked)
    }

    @Test
    fun `scans what the phone knows of the chosen kind`() = runTest(dispatcher) {
        val expected = mapOf(
            ScanKind.OBFS4 to obfs4 + obfs4(50), ScanKind.WEBTUNNEL to webtunnel, ScanKind.VANILLA to vanilla,
            ScanKind.ALL to obfs4 + obfs4(50) + webtunnel + vanilla,
        )
        for ((kind, bridges) in expected) {
            val model = scanModel(FakeServers())
            model.start(kind, ignoresSignIn = false)
            runCurrent()
            assertEquals(ScanPhase.DONE, model.scan.value.phase)
            assertEquals(bridges.toSet(), model.scan.value.results.map { it.bridge }.toSet())
            assertEquals(bridges.size, model.scan.value.total)
        }
    }

    @Test
    fun `ten answers are enough`() = runTest(dispatcher) {
        val servers = FakeServers(alive = (obfs4 + obfs4(50) + webtunnel).toSet())
        val model = scanModel(servers)
        model.start(ScanKind.ALL, ignoresSignIn = false)
        runCurrent()
        assertEquals(10, model.scan.value.answers.size)
        assertEquals("not one more contact than needed", 10, servers.asked.size)
    }

    @Test
    fun `vanilla bridges come last in a scan of all kinds and are not ticked there`() = runTest(dispatcher) {
        val found = obfs4.take(3) + vanilla
        val servers = FakeServers(alive = found.toSet())
        val model = scanModel(servers)
        model.start(ScanKind.ALL, ignoresSignIn = false)
        runCurrent()
        val answers = model.scan.value.answers.map { it.bridge }
        assertEquals(10, answers.size)
        assertEquals(obfs4.take(3).toSet(), (answers - model.unwanted.value).toSet())
        assertTrue("the others go first", servers.asked.indexOfFirst { it.startsWith("2.") } >= obfs4.size + webtunnel.size)

        val picked = answers.first { it in vanilla }
        model.want(picked, isWanted = true)
        assertEquals(obfs4.take(3).toSet() + picked, (answers - model.unwanted.value).toSet())

        model.start(ScanKind.VANILLA, ignoresSignIn = false)
        runCurrent()
        assertEquals(emptySet<Any>(), model.unwanted.value)
    }

    @Test
    fun `a new scan starts with everything ticked`() = runTest(dispatcher) {
        val model = scanModel(FakeServers(alive = obfs4.toSet()))
        model.start(ScanKind.OBFS4, ignoresSignIn = false)
        runCurrent()
        model.want(obfs4(1), isWanted = false)
        model.want(obfs4(2), isWanted = false)
        model.want(obfs4(2), isWanted = true)
        assertEquals(setOf(obfs4(1)), model.unwanted.value)
        model.start(ScanKind.OBFS4, ignoresSignIn = false)
        assertEquals(emptySet<Any>(), model.unwanted.value)
    }

    @Test
    fun `renews the lists only while connected, and shows it`() = runTest(dispatcher) {
        val web = FakeWeb(
            mapOf(Moat.MAP_URL to mapJson("ir", obfs4(50)), Collector.urls(Transport.OBFS4)[0] to obfs4.asText()),
        )
        val model = scanModel(FakeServers())
        model.renewLists()
        runCurrent()
        assertEquals(KnownLists(null, RefreshState.NOT_CONNECTED), model.lists.value)

        val connection = launch { refresher.keepFresh(web) }
        runCurrent()
        model.renewLists()
        runCurrent()
        assertEquals(KnownLists(null, RefreshState.RUNNING), model.lists.value)
        advanceTimeBy(20_000)
        val renewed = model.lists.value
        assertEquals(RefreshState.READY to RefreshResult.DONE, renewed.state to renewed.result)
        assertNotNull(renewed.renewedAtMillis)
        connection.cancel()
    }

    @Test
    fun `a failed renewal is forgotten with the connection and with the next renewal`() = runTest(dispatcher) {
        val model = scanModel(FakeServers())
        suspend fun TestScope.connect() = launch { refresher.keepFresh(FakeWeb(emptyMap())) }.also { runCurrent() }

        val first = connect()
        model.renewLists()
        runCurrent()
        assertEquals(RefreshState.RUNNING, model.lists.value.state)
        first.cancel()
        runCurrent()
        val second = connect()
        assertEquals("cut off", KnownLists(null, RefreshState.READY), model.lists.value)

        model.renewLists()
        advanceTimeBy(20_000)
        assertEquals(KnownLists(null, RefreshState.READY, RefreshResult.FAILED), model.lists.value)
        second.cancel()
        runCurrent()
        val third = connect()
        assertEquals("connected again", KnownLists(null, RefreshState.READY), model.lists.value)

        model.renewLists()
        advanceTimeBy(20_000)
        assertEquals(RefreshResult.FAILED, model.lists.value.result)
        advanceTimeBy(24 * 60 * 60 * 1_000L)
        assertEquals("the daily renewal came after it", KnownLists(null, RefreshState.READY), model.lists.value)
        third.cancel()
    }

    @Test
    fun `remembers how the user's bridges answered`() = runTest(dispatcher) {
        val own = listOf(obfs4(1), obfs4(2), snowflake("a.example"))
        val (model, lastChecks) = ownModel(FakeServers(setOf(obfs4(1)), aliveFronts = setOf("a.example")))
        model.check(own, ignoresSignIn = false)
        runCurrent()
        val checks = own.map { lastChecks.memory.value.of(it) }
        assertEquals(listOf(true, false, true), checks.map { it?.answered })
        assertEquals(listOf<Long?>(100, null, null), checks.map { it?.millis })
        assertTrue(checks.all { it != null && isToday(it.atMillis) })

        model.forgetAllBut(own.drop(1))
        runCurrent()
        assertNull(lastChecks.memory.value.of(obfs4(1)))
        assertNotNull(lastChecks.memory.value.of(obfs4(2)))
    }

    @Test
    fun `without a network the last results stay`() = runTest(dispatcher) {
        val (model, lastChecks) = ownModel(FakeServers(alive = setOf(obfs4(1))))
        model.check(listOf(obfs4(1)), ignoresSignIn = false)
        runCurrent()
        val before = lastChecks.memory.value
        networks.status.value = NetworkStatus.Offline
        model.check(listOf(obfs4(1)), ignoresSignIn = false)
        advanceTimeBy(5_000)
        assertEquals(ScanPhase.OFFLINE, model.scan.value.phase)
        assertEquals(before, lastChecks.memory.value)
    }
}
