package io.github.center2055.onionhop.connect

import io.github.center2055.onionhop.core.map.Moat
import java.io.IOException
import java.time.Duration
import java.time.ZoneOffset
import java.time.ZonedDateTime
import java.time.format.DateTimeFormatter
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.StandardTestDispatcher
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.currentTime
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder

class MoatClientTest {
    @get:Rule val folder = TemporaryFolder()

    private val log = mutableListOf<String>()

    private fun TestScope.store() =
        BridgeStore(folder.root, 1, bundled = { if (it == "map.json") "{}" else "" }, StandardTestDispatcher(testScheduler))

    private fun TestScope.client(overMeek: OverMeek) = MoatClient(store(), log::add, overMeek)
    private fun TestScope.client(web: FakeWeb) = client { request -> request(web) }

    @Test
    fun `asks for the country and keeps the answer`() = runTest {
        val web = FakeWeb(mapOf(Moat.SETTINGS_URL to settingsJson(webtunnel(1), obfs4(2))))
        val answer = client(web).askForBridges("IR")
        assertEquals(BridgeAnswer.Received(listOf(webtunnel(1), obfs4(2))), answer)
        assertEquals(listOf(Moat.requestBody("ir")), web.bodies)
        assertEquals(listOf(webtunnel(1), obfs4(2)), store().load("IR").country)
        assertFalse("bridges in the log", log.any { "1.2.3.4" in it || "example" in it })
    }

    @Test
    fun `takes the bridges for everybody if the country has none of its own`() = runTest {
        for (settings in listOf("""{"settings":[],"country":"de"}""", """{"errors":[{"code":406}]}""")) {
            val web = FakeWeb(mapOf(Moat.SETTINGS_URL to settings, Moat.DEFAULTS_URL to settingsJson(obfs4(2))))
            assertEquals(BridgeAnswer.Received(listOf(obfs4(2))), client(web).askForBridges("DE"))
        }
    }

    @Test
    fun `never lets the service guess the country`() = runTest {
        val web = FakeWeb(mapOf(Moat.DEFAULTS_URL to settingsJson(obfs4(2))))
        client(web).askForBridges(null)
        assertEquals(listOf(Moat.DEFAULTS_URL), web.asked)
    }

    @Test
    fun `an answer without bridges replaces nothing`() = runTest {
        store().saveFromTor("IR", listOf(obfs4(1)))
        val web = FakeWeb(mapOf(Moat.SETTINGS_URL to "{}", Moat.DEFAULTS_URL to "<html>blocked</html>"))
        assertEquals(BridgeAnswer.Received(emptyList()), client(web).askForBridges("IR"))
        assertEquals(listOf(obfs4(1)), store().load("IR").country)
    }

    @Test
    fun `notices a wrong clock`() = runTest {
        suspend fun answerAt(offset: Duration): BridgeAnswer {
            val date = DateTimeFormatter.RFC_1123_DATE_TIME.format(ZonedDateTime.now(ZoneOffset.UTC) + offset)
            return client(FakeWeb(mapOf(Moat.DEFAULTS_URL to settingsJson(obfs4(1))), date)).askForBridges(null)
        }
        assertFalse((answerAt(Duration.ZERO) as BridgeAnswer.Received).clockIsWrong)
        assertTrue((answerAt(Duration.ofHours(3)) as BridgeAnswer.Received).clockIsWrong)
    }

    @Test
    fun `is unreachable if meek does not start, nobody answers or it takes too long`() = runTest {
        assertEquals(BridgeAnswer.Unreachable, client { throw IOException("no meek") }.askForBridges("IR"))
        assertEquals(BridgeAnswer.Unreachable, client(FakeWeb(emptyMap())).askForBridges("IR"))
        val before = currentTime
        assertEquals(BridgeAnswer.Unreachable, client { awaitCancellation() }.askForBridges("IR"))
        assertEquals(20_000, currentTime - before)
    }

    @Test
    fun `cancelling ends meek`() = runTest {
        var running = false
        val client = client {
            running = true
            try {
                awaitCancellation()
            } finally {
                running = false
            }
        }
        val asking = (this as CoroutineScope).launch { client.askForBridges("IR") }
        runCurrent()
        assertTrue(running)
        asking.cancelAndJoin()
        assertFalse(running)
    }
}
