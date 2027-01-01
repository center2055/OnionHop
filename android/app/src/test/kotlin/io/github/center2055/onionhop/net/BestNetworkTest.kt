package io.github.center2055.onionhop.net

import io.github.center2055.onionhop.net.NetworkStatus.Offline
import io.github.center2055.onionhop.net.NetworkStatus.Online
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class BestNetworkTest {
    private val best = BestNetwork()

    @Test
    fun `a network that becomes available replaces the old one`() {
        assertEquals(Online(1), best.available(1, captivePortal = false))
        assertEquals(Online(2), best.available(2, captivePortal = false))
        assertTrue(best.isCurrent(2))
        assertFalse(best.isCurrent(1))
    }

    @Test
    fun `a lost old network does not hide the new one`() {
        best.available(1, captivePortal = false)
        best.available(2, captivePortal = false)
        assertNull(best.lost(1))
        assertNull(best.lost(1))
        assertTrue(best.isCurrent(2))
    }

    @Test
    fun `capabilities of an old network are ignored`() {
        best.available(1, captivePortal = false)
        best.available(2, captivePortal = false)
        assertNull(best.changed(1, captivePortal = true))
        assertEquals(Online(2, captivePortal = true), best.changed(2, captivePortal = true))
    }

    @Test
    fun `losing the current network goes offline and a new one comes back`() {
        best.available(1, captivePortal = false)
        assertEquals(Offline, best.lost(1))
        assertFalse(best.isCurrent(1))
        assertNull(best.lost(1))
        assertEquals(Online(3), best.available(3, captivePortal = false))
    }

    @Test
    fun `the old network can be lost before the new one appears`() {
        best.available(1, captivePortal = false)
        assertEquals(Offline, best.lost(1))
        assertEquals(Online(2), best.available(2, captivePortal = false))
    }
}
