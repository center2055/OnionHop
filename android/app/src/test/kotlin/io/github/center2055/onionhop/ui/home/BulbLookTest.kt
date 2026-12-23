package io.github.center2055.onionhop.ui.home

import io.github.center2055.onionhop.AppScope
import io.github.center2055.onionhop.ConnectionState
import io.github.center2055.onionhop.FailReason
import io.github.center2055.onionhop.core.Transport
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class BulbLookTest {
    @Test
    fun `only a checked connection reaches the internet`() {
        val connected = ConnectionState.Connected(0, Transport.DIRECT, null, AppScope.All)
        assertEquals(BulbLook(100f, 1f, BulbTone.VERIFIED), bulbLook(connected))

        val checking = bulbLook(ConnectionState.Checking(Transport.DIRECT, holdsTraffic = false))
        val failed = bulbLook(
            ConnectionState.Failed(FailReason.NOTHING_GOT_THROUGH, 100, Transport.DIRECT, 1, holdsTraffic = false),
        )
        assertTrue(checking.route < 0.9f && failed.route < 0.9f)
    }

    @Test
    fun `a blocked connection stops the line before the first layer`() {
        val states = listOf(
            ConnectionState.Reconnecting(Transport.DIRECT, null), ConnectionState.NoInternet(holdsTraffic = true),
            ConnectionState.Connected(0, Transport.DIRECT, null, AppScope.All, namesBlocked = true),
        )
        for (state in states) {
            val look = bulbLook(state)
            assertEquals(BulbTone.HOLD, look.tone)
            assertTrue(look.route < HOPS[0])
        }
        assertEquals(bulbLook(ConnectionState.Off), bulbLook(ConnectionState.NoInternet(holdsTraffic = false)))
    }

    @Test
    fun `the line reaches each relay when its layer is full, and never goes back`() {
        LAYERS_FULL_AT.forEachIndexed { layer, percent ->
            assertEquals(1f, layerFill(layer, percent), 0f)
            assertEquals(HOPS[layer], routeAt(percent), 0.001f)
        }
        val route = (0..100).map { routeAt(it.toFloat()) }
        assertEquals(route.sorted(), route)
        assertEquals(0f, layerFill(1, 15f), 0f)
    }
}
