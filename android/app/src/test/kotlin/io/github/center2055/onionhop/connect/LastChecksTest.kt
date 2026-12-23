package io.github.center2055.onionhop.connect

import io.github.center2055.onionhop.core.bridge.CheckMemory
import io.github.center2055.onionhop.core.bridge.LastCheck
import java.io.File
import kotlinx.coroutines.test.StandardTestDispatcher
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder

class LastChecksTest {
    @get:Rule val folder = TemporaryFolder()

    private val file get() = File(folder.root, "checks.json")
    private val good = LastCheck(1_000, answered = true, millis = 45)
    private val bad = LastCheck(2_000, answered = false)

    private fun TestScope.lastChecks() =
        LastChecks(TextFile(file, StandardTestDispatcher(testScheduler)), backgroundScope)

    @Test
    fun `keeps the results over a restart`() = runTest {
        lastChecks().change { it.with(mapOf(obfs4(1) to good, webtunnel(2) to bad)) }
        runCurrent()
        val restarted = lastChecks()
        runCurrent()
        assertEquals(good, restarted.memory.value.of(obfs4(1)))
        assertEquals(bad, restarted.memory.value.of(webtunnel(2)))
        assertFalse(obfs4(1).host in file.readText())
    }

    @Test
    fun `changes happen in the order of the calls`() = runTest {
        val checks = lastChecks()
        checks.change { it.with(mapOf(obfs4(1) to bad, obfs4(2) to good)) }
        checks.change { it.onlyFor(listOf(obfs4(1))) }
        checks.change { it.with(mapOf(obfs4(1) to good)) }
        runCurrent()
        assertEquals(good, checks.memory.value.of(obfs4(1)))
        assertNull(checks.memory.value.of(obfs4(2)))
        assertEquals(checks.memory.value, CheckMemory.fromJson(file.readText()))
    }

    @Test
    fun `starts empty with a damaged file and replaces it`() = runTest {
        file.writeText("{\"entries\":{\"a\"")
        val checks = lastChecks()
        runCurrent()
        assertEquals(CheckMemory(), checks.memory.value)
        checks.change { it.with(mapOf(obfs4(1) to good)) }
        runCurrent()
        assertEquals(good, CheckMemory.fromJson(file.readText()).of(obfs4(1)))
    }

    @Test
    fun `writes nothing before there is something to keep`() = runTest {
        lastChecks().change { it.onlyFor(listOf(obfs4(1))) }
        runCurrent()
        assertFalse(file.exists())
    }
}
