package io.github.center2055.onionhop.ui.bridge

import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.connect.CheckedBridge
import io.github.center2055.onionhop.connect.RefreshResult
import io.github.center2055.onionhop.connect.RefreshState
import io.github.center2055.onionhop.connect.ScanPhase
import io.github.center2055.onionhop.connect.ScanState
import io.github.center2055.onionhop.connect.obfs4
import io.github.center2055.onionhop.connect.snowflake
import io.github.center2055.onionhop.connect.vanilla
import io.github.center2055.onionhop.connect.webtunnel
import java.time.Instant
import java.time.ZoneId
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class ScanTextTest {
    private val silent = (1..12).map { CheckedBridge(obfs4(it), answered = false) }
    private val answer = CheckedBridge(obfs4(20), answered = true, millis = 45)

    private fun ScanState.obstacle() = obstacle(R.string.scan_nothing)

    @Test
    fun `says that nothing answered only if all were asked`() {
        assertEquals(R.string.scan_nothing, ScanState(ScanPhase.DONE, 12, silent).obstacle())
        assertNull(ScanState(ScanPhase.STOPPED, 40, silent).obstacle())
        assertNull(ScanState(ScanPhase.RUNNING, 12, silent).obstacle())
        assertNull(ScanState(ScanPhase.DONE, 13, silent + answer).obstacle())
    }

    @Test
    fun `blames the network where that is the reason`() {
        for (phase in listOf(ScanPhase.OFFLINE, ScanPhase.SIGN_IN, ScanPhase.NETWORK_CHANGED)) {
            val text = ScanState(phase, 40, silent).obstacle()
            assertTrue("$phase", text != null && text != R.string.scan_nothing)
        }
    }

    @Test
    fun `says that nothing answered after a scan behind a sign-in page that the user wanted`() {
        val scan = ScanState(ScanPhase.SIGN_IN, 12, silent, ignoresSignIn = true)
        assertEquals(R.string.scan_nothing, scan.obstacle())
        assertEquals("still not the fault of the bridges", emptyList<Any>(), scan.reliable)
    }

    @Test
    fun `offers other ways if only vanilla bridges answered, but not if the user asked for those alone`() {
        val living = CheckedBridge(vanilla(1), answered = true, millis = 62)
        val scan = ScanState(ScanPhase.DONE, 13, silent + living)
        assertTrue(scan.foundOnlyVanilla)
        assertNull("one has answered", scan.obstacle())
        for (results in listOf(listOf(living), silent, scan.results + answer)) {
            assertFalse(scan.copy(results = results).foundOnlyVanilla)
        }
        assertFalse(scan.copy(phase = ScanPhase.RUNNING).foundOnlyVanilla)
        assertFalse(scan.copy(phase = ScanPhase.STOPPED).foundOnlyVanilla)
    }

    @Test
    fun `talks only now and then while it runs, and gives the exact number at the end`() {
        val running = (0..120).map { ScanState(ScanPhase.RUNNING, 120, List(it) { answer }).spokenCount }
        assertEquals(listOf(0, 30, 60, 90, 120), running.distinct())
        assertEquals(listOf(0), (0..4).map { ScanState(ScanPhase.RUNNING, 4, List(it) { answer }).spokenCount }.distinct())
        assertEquals(12, ScanState(ScanPhase.STOPPED, 120, silent).spokenCount)
    }

    @Test
    fun `offers to delete silent bridges only if others answered`() {
        val own = listOf(obfs4(1), obfs4(20), obfs4(99))
        val done = ScanState(ScanPhase.DONE, 13, silent + answer)
        assertEquals(listOf(obfs4(1)), done.silentAmong(own))
        assertEquals("deleted already", emptyList<Any>(), done.silentAmong(own - obfs4(1)))
        assertEquals(listOf(obfs4(1)), done.copy(phase = ScanPhase.STOPPED).silentAmong(own))
        assertEquals(emptyList<Any>(), done.copy(results = silent).silentAmong(own))
        for (phase in listOf(ScanPhase.RUNNING, ScanPhase.OFFLINE, ScanPhase.NETWORK_CHANGED)) {
            assertEquals("$phase", emptyList<Any>(), done.copy(phase = phase).silentAmong(own))
        }
    }

    /** Snowflake answers through a large website, even where the network blocks every direct contact. */
    @Test
    fun `an answer from another kind of bridge does not make the silent ones look dead`() {
        val living = CheckedBridge(snowflake("front.example"), answered = true)
        val scan = ScanState(ScanPhase.DONE, 14, silent + living + CheckedBridge(webtunnel(1), answered = false))
        val own = scan.results.map { it.bridge }
        assertEquals(emptyList<Any>(), scan.silentAmong(own))
        val withAnswer = scan.copy(results = scan.results + answer)
        assertEquals(silent.map { it.bridge }, withAnswer.silentAmong(own))
    }

    @Test
    fun `the row of the lists says what is in the way before anything else`() {
        for (result in RefreshResult.entries + null) {
            assertEquals(R.string.scan_lists_connect, KnownLists(null, RefreshState.NOT_CONNECTED, result).note)
            assertEquals(R.string.scan_lists_running, KnownLists(null, RefreshState.RUNNING, result).note)
        }
        val results = RefreshResult.entries.map { KnownLists(1, RefreshState.READY, it).note }
        assertEquals(RefreshResult.entries.size, results.filterNotNull().toSet().size)
        assertNull(KnownLists(1, RefreshState.READY).note)
    }

    @Test
    fun `a day ends at midnight where the user is`() {
        val zone = ZoneId.of("Asia/Tehran")
        val evening = Instant.parse("2026-12-23T20:00:00Z").toEpochMilli() // 23:30 there
        val hour = 60 * 60 * 1_000L
        assertTrue(isToday(evening, evening + hour / 3, zone))
        assertFalse(isToday(evening, evening + hour, zone))
        assertTrue(isToday(evening, evening + hour, ZoneId.of("UTC")))
        assertFalse(isToday(evening, evening + 24 * hour, zone))
        assertFalse(isToday(Long.MAX_VALUE, evening, zone))
    }
}
