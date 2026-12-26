package io.github.center2055.onionhop.connect

import io.github.center2055.onionhop.core.update.LatestVersion
import io.github.center2055.onionhop.net.WebRoute
import java.io.File
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.StandardTestDispatcher
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder

class UpdateCheckTest {
    @get:Rule val folder = TemporaryFolder()

    private val saved get() = File(folder.root, "latest.json")
    private val newVersion = LatestVersion(3_14_00_90, "3.14.0")
    private val newFile = """{"versionCode": 3140090, "versionName": "3.14.0"}"""
    private val web = FakeWeb(mapOf(LatestVersion.URLS[0] to newFile))

    private fun TestScope.updates(ownVersionCode: Int = 3_13_00_90) =
        UpdateCheck(TextFile(saved, StandardTestDispatcher(testScheduler)), ownVersionCode, backgroundScope)
            .also { runCurrent() }

    /** A connection that lasts for [seconds]. */
    private suspend fun TestScope.connected(updates: UpdateCheck, web: WebRoute, seconds: Long = 300) {
        val checking = launch { updates.keepChecking(web) }
        advanceTimeBy(seconds * 1_000)
        checking.cancelAndJoin()
    }

    private fun hoursPass(hours: Long) =
        assertTrue(saved.setLastModified(System.currentTimeMillis() - hours * 60 * 60 * 1_000))

    @Test
    fun `finds a newer version and still knows it after a restart`() = runTest {
        val updates = updates()
        assertNull(updates.newer.value)
        connected(updates, web)
        assertEquals(newVersion, updates.newer.value)
        assertEquals(newVersion, updates().newer.value)
    }

    @Test
    fun `says nothing about its own version or an older one`() = runTest {
        for (own in listOf(newVersion.versionCode, newVersion.versionCode + 1)) {
            saved.delete()
            val updates = updates(own)
            connected(updates, web)
            assertNull(updates.newer.value)
        }
        assertNull("after the update", updates(newVersion.versionCode).newer.value)
    }

    @Test
    fun `lets the user go first and asks once a day`() = runTest {
        connected(updates(), web, seconds = 29)
        assertEquals(emptyList<String>(), web.asked)
        connected(updates(), web)
        connected(updates(), web)
        assertEquals(1, web.asked.size)
        hoursPass(23)
        connected(updates(), web)
        assertEquals(1, web.asked.size)
        hoursPass(25)
        connected(updates(), web)
        assertEquals(2, web.asked.size)
    }

    @Test
    fun `asks right away when the user wants, also twice on one day`() = runTest {
        val updates = updates()
        updates.askNow()
        assertEquals("only through Tor", UpdateStatus.NOT_CONNECTED, updates.status.value)
        connected(updates, web)
        val checking = launch { updates.keepChecking(web) }
        runCurrent()
        assertEquals(UpdateStatus.READY, updates.status.value)
        for (asked in 2..3) {
            updates.askNow()
            assertEquals(UpdateStatus.ASKING, updates.status.value)
            advanceTimeBy(5_000)
            assertEquals(UpdateStatus.ANSWERED, updates.status.value)
            assertEquals(asked, web.asked.size)
        }
        checking.cancelAndJoin()
        assertEquals(UpdateStatus.NOT_CONNECTED, updates.status.value)
    }

    @Test
    fun `says so if a question by hand gets no answer, but not after its own`() = runTest {
        val updates = updates()
        val checking = launch { updates.keepChecking(FakeWeb(emptyMap())) }
        advanceTimeBy(40_000)
        assertEquals(UpdateStatus.READY, updates.status.value)
        updates.askNow()
        advanceTimeBy(5_000)
        assertEquals(UpdateStatus.NO_ANSWER, updates.status.value)
        checking.cancelAndJoin()
    }

    @Test
    fun `a question by hand does not hang on a slow route, and ends with the connection`() = runTest {
        val updates = updates()
        val checking = launch { updates.keepChecking { _, _ -> awaitCancellation() } }
        runCurrent()
        updates.askNow()
        advanceTimeBy(61_000)
        assertEquals(UpdateStatus.NO_ANSWER, updates.status.value)
        updates.askNow()
        runCurrent()
        checking.cancelAndJoin()
        assertEquals(UpdateStatus.NOT_CONNECTED, updates.status.value)
    }

    @Test
    fun `asks every day while one connection lasts`() = runTest {
        connected(updates(), web, seconds = 3 * 24 * 60 * 60)
        assertEquals(3, web.asked.size)
    }

    @Test
    fun `asks the second mirror if the first one has nothing useful`() = runTest {
        for (first in listOf("<html>blocked</html>", null)) {
            saved.delete()
            val updates = updates()
            val answers = LatestVersion.URLS.zip(listOf(first, newFile)).mapNotNull { (url, text) -> text?.let { url to it } }
            connected(updates, FakeWeb(answers.toMap()))
            assertEquals(newVersion, updates.newer.value)
        }
    }

    @Test
    fun `a missing file changes nothing and is not asked for again on the same day`() = runTest {
        connected(updates(), web)
        hoursPass(25)
        val nothing = FakeWeb(emptyMap())
        val updates = updates()
        repeat(3) { connected(updates, nothing) }
        assertEquals(LatestVersion.URLS, nothing.asked)
        assertEquals(newVersion, updates.newer.value)
        assertEquals(newVersion, updates().newer.value)
    }

    @Test
    fun `an unexpected error or a slow route does not get out`() = runTest {
        for (bad in listOf(WebRoute { _, _ -> error("bug") }, WebRoute { _, _ -> awaitCancellation() })) {
            saved.delete()
            val updates = updates()
            connected(updates, bad)
            assertNull(updates.newer.value)
            assertTrue(saved.exists())
        }
    }

    @Test
    fun `a question that the end of the connection cuts off does not count`() = runTest {
        connected(updates(), { _, _ -> awaitCancellation() }, seconds = 40)
        assertEquals(false, saved.exists())
        connected(updates(), web)
        assertEquals(1, web.asked.size)
    }
}
