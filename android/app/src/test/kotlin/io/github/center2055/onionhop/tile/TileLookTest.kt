package io.github.center2055.onionhop.tile

import io.github.center2055.onionhop.AppScope
import io.github.center2055.onionhop.ConnectionState
import io.github.center2055.onionhop.ExitInfo
import io.github.center2055.onionhop.FailReason
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.core.Bootstrap
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.tile.TileLook.Tap
import org.junit.Assert.assertEquals
import org.junit.Test

class TileLookTest {
    private fun failed(reason: FailReason, holdsTraffic: Boolean = false) =
        tileLook(ConnectionState.Failed(reason, 0, null, 0, holdsTraffic))

    @Test
    fun `off connects`() =
        assertEquals(TileLook(false, R.string.tile_off, Tap.CONNECT), tileLook(ConnectionState.Off))

    @Test
    fun `without the VPN permission the app opens`() =
        assertEquals(Tap.OPEN_APP, tileLook(ConnectionState.NeedsPermission).onTap)

    @Test
    fun `progress does not change the tile, and a tap cancels`() {
        fun connecting(percent: Int) =
            tileLook(ConnectionState.Connecting(Transport.OBFS4, 1, 3, Bootstrap(percent, "conn"), null, false))

        assertEquals(connecting(10), connecting(80))
        assertEquals(TileLook(true, R.string.tile_connecting, Tap.DISCONNECT), connecting(10))
        assertEquals(connecting(10), tileLook(ConnectionState.Preparing(false)))
    }

    @Test
    fun `connected shows the exit country once it is known`() {
        fun connected(exit: ExitInfo?) = tileLook(ConnectionState.Connected(0, Transport.DIRECT, exit, AppScope.All))

        assertEquals(TileLook(true, R.string.tile_on, Tap.DISCONNECT), connected(null))
        assertEquals("se", connected(ExitInfo("192.0.2.1", "se")).exitCountry)
    }

    @Test
    fun `while the internet is blocked a tap shows why instead of lifting the block`() {
        val blocked = TileLook(true, R.string.tile_blocked, Tap.OPEN_APP)
        assertEquals(blocked, tileLook(ConnectionState.Reconnecting(Transport.OBFS4, null)))
        assertEquals(blocked, failed(FailReason.TOR_STOPPED, holdsTraffic = true))
        val exit = ExitInfo("192.0.2.1", "se")
        val namesBlocked = ConnectionState.Connected(0, Transport.DIRECT, exit, AppScope.All, namesBlocked = true)
        assertEquals(blocked, tileLook(namesBlocked))
        assertEquals(Tap.OPEN_APP, tileLook(ConnectionState.NoInternet(holdsTraffic = true)).onTap)
        assertEquals(Tap.DISCONNECT, tileLook(ConnectionState.NoInternet(holdsTraffic = false)).onTap)
    }

    @Test
    fun `a failure opens the app, but another VPN just means off`() {
        assertEquals(TileLook(false, R.string.tile_failed, Tap.OPEN_APP), failed(FailReason.NOTHING_GOT_THROUGH))
        assertEquals(tileLook(ConnectionState.Off), failed(FailReason.VPN_TURNED_OFF))
    }
}
