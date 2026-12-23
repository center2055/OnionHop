@file:OptIn(ExperimentalCoroutinesApi::class)

package io.github.center2055.onionhop.core.smart

import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.delay
import kotlinx.coroutines.test.currentTime
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import kotlinx.coroutines.withTimeout
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.IOException
import java.util.concurrent.atomic.AtomicInteger

class TrafficCheckTest {
    @Test
    fun `all answer`() = runTest {
        val result = checkTraffic { true }
        assertEquals(TrafficResult(answered = 2, asked = 3), result)
        assertTrue(result.carriesTraffic)
    }

    @Test
    fun `all hang for two full rounds`() = runTest {
        val result = checkTraffic { awaitCancellation() }
        assertEquals(TrafficResult(answered = 0, asked = 6), result)
        assertFalse(result.carriesTraffic)
        assertEquals(50_000, currentTime)
    }

    @Test
    fun `all fail`() = runTest {
        assertEquals(TrafficResult(answered = 0, asked = 6), checkTraffic { throw IOException("reset") })
        assertEquals(TrafficResult(answered = 0, asked = 6), checkTraffic { false })
    }

    @Test
    fun `one answer per round is enough`() = runTest {
        val result = checkTraffic { url -> TRAFFIC_CHECK_URLS.indexOf(url) % 3 == 1 || awaitCancellation() }
        assertEquals(TrafficResult(answered = 2, asked = 6), result)
        assertEquals("the second answer ends the round", 25_000, currentTime)
    }

    @Test
    fun `one answer in all is not enough`() = runTest {
        assertFalse(checkTraffic { it == TRAFFIC_CHECK_URLS.last() }.carriesTraffic)
    }

    @Test
    fun `the third request does not hold up two answers`() = runTest {
        checkTraffic { url -> if (url == TRAFFIC_CHECK_URLS.first()) awaitCancellation() else true }
        assertEquals(0, currentTime)
    }

    @Test
    fun `both rounds together ask six different hosts`() = runTest {
        val asked = mutableListOf<String>()
        checkTraffic { asked += it; false }
        assertEquals(TRAFFIC_CHECK_URLS, asked)
        assertTrue(asked.all { it.startsWith("https://") })
        assertEquals(6, asked.map { it.removePrefix("https://").substringBefore('/') }.distinct().size)
    }

    @Test
    fun `a request's own timeout is a failed request`() = runTest {
        val result = checkTraffic { withTimeout(1_000) { awaitCancellation() } }
        assertEquals(TrafficResult(answered = 0, asked = 6), result)
    }

    @Test
    fun `the user's cancel goes through and ends the requests`() = runTest {
        val running = AtomicInteger()
        val check = async {
            checkTraffic {
                running.incrementAndGet()
                try { awaitCancellation() } finally { running.decrementAndGet() }
            }
        }
        delay(5_000)
        assertEquals(3, running.get())
        check.cancel()
        runCurrent()
        assertTrue(check.isCancelled)
        assertEquals(0, running.get())
        assertTrue(runCatching { check.await() }.exceptionOrNull() is CancellationException)
    }
}
