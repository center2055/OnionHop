package io.github.center2055.onionhop.ui.home

import io.github.center2055.onionhop.vpn.Traffic
import io.github.center2055.onionhop.vpn.TrafficReading
import org.junit.Assert.assertEquals
import org.junit.Test

class TrafficSpeedTest {
    private val speed = TrafficSpeed()

    private fun at(millis: Long, sent: Long, received: Long) =
        speed.add(TrafficReading(Traffic(sent, received), millis))

    @Test
    fun `nobody knows the speed from a single look`() {
        assertEquals(TrafficNow(Traffic.None, Traffic(500, 5_000), 60_000), at(60_000, 500, 5_000))
    }

    @Test
    fun `the speed is the average of the last seconds`() {
        at(1_000, 0, 0)
        assertEquals(Traffic(100, 3_000), at(2_000, 100, 3_000).perSecond)
        assertEquals(Traffic(50, 1_500), at(3_000, 100, 3_000).perSecond)
        assertEquals(Traffic(33, 1_000), at(4_000, 100, 3_000).perSecond)
        assertEquals(Traffic(0, 0), at(5_000, 100, 3_000).perSecond)
    }

    @Test
    fun `what came while nobody looked is not taken for speed`() {
        at(1_000, 0, 0)
        assertEquals(TrafficNow(Traffic.None, Traffic(900, 90_000), 60_000), at(60_000, 900, 90_000))
        assertEquals(Traffic(10, 100), at(61_000, 910, 90_100).perSecond)
    }

    @Test
    fun `another connection starts at zero and not below`() {
        at(1_000, 900, 90_000)
        assertEquals(TrafficNow(atMillis = 2_000), at(2_000, 0, 0))
        assertEquals(Traffic(5, 7), at(3_000, 5, 7).perSecond)
    }

    @Test
    fun `two looks at the same time do no harm`() {
        at(1_000, 0, 0)
        assertEquals(Traffic.None, at(1_000, 0, 0).perSecond)
    }
}
