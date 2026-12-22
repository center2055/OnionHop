@file:OptIn(ExperimentalCoroutinesApi::class)

package io.github.center2055.onionhop.core.smart

import io.github.center2055.onionhop.core.Transport.MEEK
import io.github.center2055.onionhop.core.Transport.OBFS4
import io.github.center2055.onionhop.core.Transport.SNOWFLAKE
import io.github.center2055.onionhop.core.Transport.WEBTUNNEL
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.delay
import kotlinx.coroutines.test.currentTime
import kotlinx.coroutines.test.runTest
import kotlinx.coroutines.withTimeout
import org.junit.Assert.assertEquals
import org.junit.Test
import java.io.IOException

class ReachabilityTest {
    private val all = listOf(WEBTUNNEL, SNOWFLAKE, OBFS4, MEEK)

    @Test
    fun `transports are measured at once and missing results stay missing`() = runTest {
        val counts = measureReachability(all) { transport ->
            when (transport) {
                WEBTUNNEL -> { delay(3_000); 0 }
                SNOWFLAKE -> { delay(4_000); 2 }
                OBFS4 -> throw IOException("no route")
                else -> null
            }
        }
        assertEquals(mapOf(WEBTUNNEL to 0, SNOWFLAKE to 2), counts)
        assertEquals(4_000, currentTime)
    }

    @Test
    fun `after ten seconds the finished results count`() = runTest {
        val counts = measureReachability(all) { if (it == OBFS4) 3 else awaitCancellation() }
        assertEquals(mapOf(OBFS4 to 3), counts)
        assertEquals(10_000, currentTime)
    }

    @Test
    fun `a timeout inside a probe harms nobody else`() = runTest {
        val counts = measureReachability(all) { transport ->
            if (transport == MEEK) withTimeout(100) { awaitCancellation() }
            delay(1_000)
            1
        }
        assertEquals(mapOf(WEBTUNNEL to 1, SNOWFLAKE to 1, OBFS4 to 1), counts)
    }
}
