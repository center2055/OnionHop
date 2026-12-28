package io.github.center2055.onionhop.connect

import io.github.center2055.onionhop.connect.RefreshState.NOT_CONNECTED
import io.github.center2055.onionhop.connect.RefreshState.READY
import io.github.center2055.onionhop.connect.RefreshState.RUNNING
import io.github.center2055.onionhop.core.Transport.OBFS4
import io.github.center2055.onionhop.core.Transport.VANILLA
import io.github.center2055.onionhop.core.Transport.WEBTUNNEL
import io.github.center2055.onionhop.core.map.Collector
import io.github.center2055.onionhop.core.map.Moat
import io.github.center2055.onionhop.net.WebRoute
import java.io.File
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.StandardTestDispatcher
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.currentTime
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder

class BridgeRefresherTest {
    @get:Rule val folder = TemporaryFolder()

    private val newList = (1..20).map(::obfs4)
    private val answers = mapOf(
        Moat.MAP_URL to mapJson("ir", webtunnel(1)),
        Collector.urls(OBFS4)[0] to newList.asText(),
        Collector.urls(WEBTUNNEL)[1] to (1..20).map(::webtunnel).asText(),
        Collector.urls(VANILLA)[0] to (1..20).map(::vanilla).asText(),
        Moat.SETTINGS_URL to settingsJson(webtunnel(30)),
    )

    private fun TestScope.store() =
        BridgeStore(folder.root, 1, bundled = { if (it == "map.json") "{}" else "" }, StandardTestDispatcher(testScheduler))

    private fun TestScope.refresher(country: String? = "IR") = BridgeRefresher(store(), { country }, log = {})

    /** A connection that lasts for [seconds]. */
    private suspend fun TestScope.connected(
        web: WebRoute,
        refresher: BridgeRefresher = refresher(),
        seconds: Long = 200,
        meanwhile: suspend () -> Unit = {},
    ) {
        val upkeep = launch { refresher.keepFresh(web) }
        runCurrent()
        meanwhile()
        advanceTimeBy(seconds * 1_000)
        upkeep.cancelAndJoin()
    }

    private fun hoursPass(hours: Long) =
        assertTrue(File(folder.root, "map.json").setLastModified(System.currentTimeMillis() - hours * 60 * 60 * 1_000))

    @Test
    fun `gets the map, the lists and the bridges of the country`() = runTest {
        connected(FakeWeb(answers))
        val known = store().load("IR")
        assertEquals(listOf(webtunnel(30), webtunnel(1)), known.country)
        assertEquals(newList.toSet() + (1..20).map(::webtunnel) + (1..20).map(::vanilla), known.others.toSet())
    }

    @Test
    fun `lets the user go first and works once a day`() = runTest {
        val web = FakeWeb(answers)
        connected(web, seconds = 29)
        assertEquals(0, web.asked.size)
        connected(web)
        val requests = web.asked.size
        assertTrue(requests > 0)
        connected(web)
        assertEquals(requests, web.asked.size)

        hoursPass(25)
        connected(web)
        assertEquals(2 * requests, web.asked.size)
    }

    @Test
    fun `goes on once a day during a long connection, also after a failure`() = runTest {
        for (web in listOf(FakeWeb(answers), FakeWeb(emptyMap()))) {
            folder.root.listFiles()?.forEach(File::delete)
            connected(web, seconds = 3 * 24 * 60 * 60)
            assertEquals(3, web.asked.count { it == Moat.MAP_URL })
        }
    }

    @Test
    fun `asks for bridges only where Tor is likely to be blocked`() = runTest {
        for (country in listOf("DE", null)) {
            folder.root.listFiles()?.forEach(File::delete)
            val web = FakeWeb(answers)
            connected(web, refresher(country))
            assertTrue(web.asked.isNotEmpty())
            assertTrue(Moat.SETTINGS_URL !in web.asked)
        }
    }

    @Test
    fun `keeps what it has if the new files are bad, and tries again next time`() = runTest {
        store().saveList(OBFS4, listOf(obfs4(99)))
        val short = Collector.urls(OBFS4).associateWith { newList.take(3).asText() }
        for (map in listOf("<html>error</html>", mapJson("ir", webtunnel(1)))) {
            connected(FakeWeb(short + (Moat.MAP_URL to map)), refresher("DE"))
            assertEquals(listOf(obfs4(99)), store().load("DE").others)
            assertNull(store().renewedAtMillis)
        }
    }

    /** Automatic never uses it. */
    @Test
    fun `the vanilla list neither holds up the others nor counts as a renewal`() = runTest {
        val web = FakeWeb(answers)
        connected({ request, maxBytes ->
            if (request.url.toString() in Collector.urls(VANILLA)) awaitCancellation() else web.fetch(request, maxBytes)
        })
        assertEquals(listOf(webtunnel(30), webtunnel(1)), store().load("IR").country)

        folder.root.listFiles()?.forEach(File::delete)
        connected(FakeWeb(answers.filterKeys { it == Moat.MAP_URL || it in Collector.urls(VANILLA) }))
        assertEquals((1..20).map(::vanilla).toSet(), store().load("DE").others.toSet())
        assertNull(store().renewedAtMillis)
    }

    @Test
    fun `gives up on a slow route in time`() = runTest {
        val refresher = refresher()
        val states = mutableListOf<RefreshState>()
        backgroundScope.launch { refresher.state.collect(states::add) }
        connected({ _, _ -> awaitCancellation() }, refresher, seconds = 149)
        assertEquals(listOf(NOT_CONNECTED, READY, RUNNING, NOT_CONNECTED), states)
        states.clear()
        connected({ _, _ -> awaitCancellation() }, refresher, seconds = 151)
        assertEquals(listOf(READY, RUNNING, READY, NOT_CONNECTED), states)
    }

    @Test
    fun `one that is cut short is not done`() = runTest {
        val web = FakeWeb(answers)
        connected(web, seconds = 31)
        val requests = web.asked.size
        assertTrue(requests > 0)
        assertNull(store().renewedAtMillis)
        advanceTimeBy(60_000)
        assertEquals("nothing goes on without the connection", requests, web.asked.size)
    }

    @Test
    fun `an unexpected error does not get out`() = runTest {
        connected({ _, _ -> error("bug") })
        assertNull(store().renewedAtMillis)
    }

    @Test
    fun `the user does not have to wait, and gets nothing new within the hour`() = runTest {
        val web = FakeWeb(answers)
        val refresher = refresher()
        connected(web, refresher) {
            assertEquals(RefreshResult.DONE, refresher.refreshNow())
            assertTrue("it took $currentTime", currentTime < 30_000)
            val requests = web.asked.size
            assertEquals(RefreshResult.UP_TO_DATE, refresher.refreshNow())
            assertEquals(requests, web.asked.size)

            hoursPass(2)
            assertEquals(RefreshResult.DONE, refresher.refreshNow())
            assertEquals(2 * requests, web.asked.size)
        }
    }

    @Test
    fun `never renews twice at the same time`() = runTest {
        val web = FakeWeb(answers)
        val refresher = refresher()
        connected(web, refresher) {
            val first = async { refresher.refreshNow() }
            val second = async { refresher.refreshNow() }
            assertEquals(listOf(RefreshResult.DONE, RefreshResult.UP_TO_DATE), awaitAll(first, second))
        }
        assertEquals(web.asked.distinct(), web.asked)
    }

    @Test
    fun `tells the user that it failed, and may be asked again`() = runTest {
        val web = FakeWeb(emptyMap())
        val refresher = refresher()
        connected(web, refresher) {
            assertEquals(RefreshResult.FAILED, refresher.refreshNow())
            assertEquals(RefreshResult.FAILED, refresher.refreshNow())
        }
        assertEquals(2, web.asked.count { it == Moat.MAP_URL })
    }

    @Test
    fun `without a connection nothing is sent, also not later`() = runTest {
        val web = FakeWeb(answers)
        val refresher = refresher()
        assertEquals(RefreshResult.FAILED, refresher.refreshNow())
        connected(web, refresher, seconds = 20)
        assertEquals(0, web.asked.size)
    }

    @Test
    fun `the end of the connection ends the renewal of the user`() = runTest {
        val web = FakeWeb(answers)
        val refresher = refresher()
        val upkeep = launch { refresher.keepFresh(web) }
        runCurrent()
        val result = async { refresher.refreshNow() }
        advanceTimeBy(700)
        upkeep.cancelAndJoin()
        assertEquals(RefreshResult.FAILED, result.await())
        val requests = web.asked.size
        advanceTimeBy(60_000)
        assertEquals(requests, web.asked.size)
        assertNull(store().renewedAtMillis)
    }
}
