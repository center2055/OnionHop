package io.github.center2055.onionhop.vpn

import org.junit.Assert.assertEquals
import org.junit.Test

class TrafficCountTest {
    private val count = TrafficCount()

    @Test
    fun `an engine that starts over does not take anything away`() {
        assertEquals(Traffic(10, 100), count.read(Traffic(10, 100)))
        assertEquals(Traffic(15, 150), count.read(Traffic(15, 150)))
        assertEquals(Traffic(17, 153), count.read(Traffic(2, 3)))
        assertEquals(Traffic(19, 153), count.read(Traffic(4, 3)))
    }

    @Test
    fun `an engine that has stopped can go on with more than before`() {
        count.read(Traffic(10, 100))
        assertEquals(Traffic(10, 100), count.read(Traffic.None))
        assertEquals(Traffic(10, 100), count.read(Traffic.None))
        assertEquals(Traffic(30, 300), count.read(Traffic(20, 200)))
    }

    @Test
    fun `the engine may be on its way to zero`() {
        count.read(Traffic(10, 100))
        assertEquals(Traffic(10, 100), count.read(Traffic(0, 100)))
        assertEquals(Traffic(10, 100), count.read(Traffic.None))
        assertEquals(Traffic(11, 101), count.read(Traffic(1, 1)))
    }
}
