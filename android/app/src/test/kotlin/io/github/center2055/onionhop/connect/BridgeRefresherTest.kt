package io.github.center2055.onionhop.connect

import io.github.center2055.onionhop.core.Transport.OBFS4
import io.github.center2055.onionhop.core.Transport.WEBTUNNEL
import io.github.center2055.onionhop.core.map.Collector
import io.github.center2055.onionhop.core.map.Moat
import io.github.center2055.onionhop.net.WebRoute
import java.io.File
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.StandardTestDispatcher
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.currentTime
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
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
        Moat.SETTINGS_URL to settingsJson(webtunnel(30)),
    )

    private fun TestScope.store() =
        BridgeStore(folder.root, 1, bundled = { if (it == "map.json") "{}" else "" }, StandardTestDispatcher(testScheduler))

    private suspend fun TestScope.refresh(web: WebRoute, country: String? = "IR") =
        BridgeRefresher(store(), { country }, log = {}).refreshIfOld(web)

    @Test
    fun `gets the map, the lists and the bridges of the country`() = runTest {
        refresh(FakeWeb(answers))
        val known = store().load("IR")
        assertEquals(listOf(webtunnel(30), webtunnel(1)), known.country)
        assertEquals(newList.toSet() + (1..20).map(::webtunnel), known.others.toSet())
    }

    @Test
    fun `lets the user go first and works once a day`() = runTest {
        val web = FakeWeb(answers)
        refresh(web)
        assertTrue(currentTime >= 30_000)
        val requests = web.asked.size
        refresh(web)
        assertEquals(requests, web.asked.size)

        File(folder.root, "map.json").setLastModified(System.currentTimeMillis() - 25 * 60 * 60 * 1_000)
        refresh(web)
        assertEquals(2 * requests, web.asked.size)
    }

    @Test
    fun `asks for bridges only where Tor is likely to be blocked`() = runTest {
        for (country in listOf("DE", null)) {
            folder.root.listFiles()?.forEach(File::delete)
            val web = FakeWeb(answers)
            refresh(web, country)
            assertTrue(Moat.SETTINGS_URL !in web.asked)
        }
    }

    @Test
    fun `keeps what it has if the new files are bad, and tries again next time`() = runTest {
        store().saveList(OBFS4, listOf(obfs4(99)))
        val web = FakeWeb(
            Collector.urls(OBFS4).associateWith { newList.take(3).asText() } + (Moat.MAP_URL to "<html>error</html>"),
        )
        refresh(web, "DE")
        assertEquals(listOf(obfs4(99)), store().load("DE").others)
        assertEquals(0, store().refreshedAtMillis)
    }

    @Test
    fun `gives up on a slow route in time`() = runTest {
        refresh({ _, _ -> awaitCancellation() })
        assertEquals(30_000L + 120_000, currentTime)
    }

    @Test
    fun `one that is cut short is not done`() = runTest {
        val web = FakeWeb(answers)
        val refreshing = launch { refresh(web) }
        delay(31_000)
        refreshing.cancelAndJoin()
        assertTrue(web.asked.isNotEmpty())
        assertEquals(0, store().refreshedAtMillis)
    }

    @Test
    fun `an unexpected error does not get out`() = runTest {
        refresh({ _, _ -> error("bug") })
        assertEquals(0, store().refreshedAtMillis)
    }
}
