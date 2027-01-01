package io.github.center2055.onionhop.ui.home

import io.github.center2055.onionhop.AppScope
import io.github.center2055.onionhop.ConnectionState
import io.github.center2055.onionhop.FailReason
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.core.update.LatestVersion
import io.github.center2055.onionhop.settings.ConnectionMode
import io.github.center2055.onionhop.settings.Settings
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class NoticesTest {
    private val version = LatestVersion(3_14_00_90, "3.14.0")

    @Test
    fun `one at a time, the most important first`() {
        val settings = Settings()
        assertEquals(HomeRow.NewVersion(version), Notices(newVersion = version).first(settings, canOfferTile = true))
        assertEquals(
            HomeRow.Background,
            Notices(newVersion = version).first(settings, canOfferTile = true, needsBackground = true),
        )
        assertEquals(HomeRow.TileOffer, Notices().first(settings, canOfferTile = true))
        assertNull(Notices().first(settings, canOfferTile = false))
    }

    @Test
    fun `the X hides exactly this version`() {
        val hidden = Settings(tileOffered = true).without(HomeRow.NewVersion(version))
        assertNull(Notices(newVersion = version).first(hidden, canOfferTile = true))
        val next = LatestVersion(version.versionCode + 1, "3.14.1")
        assertEquals(HomeRow.NewVersion(next), Notices(newVersion = next).first(hidden, canOfferTile = true))
    }

    @Test
    fun `the tile is offered only until there is an answer`() {
        assertNull(Notices().first(Settings().without(HomeRow.TileOffer), canOfferTile = true))
    }

    @Test
    fun `a notice takes the place of the browser check and Home does not grow`() {
        fun ui(state: ConnectionState) = homeUi(state, Settings(), AppScope.All, lockdown = false)
        val connected = ui(ConnectionState.Connected(1_000, Transport.DIRECT, null, AppScope.All))
        val notice = HomeRow.NewVersion(version)
        assertEquals(connected.rows.dropLast(1) + notice, connected.with(notice).rows)
        assertTrue(connected.with(null).rows.last() is HomeRow.BrowserCheck)
        val blocked = ui(ConnectionState.Connected(1_000, Transport.DIRECT, null, AppScope.All, namesBlocked = true))
        assertEquals("a problem is more important", blocked, blocked.with(notice))
        assertEquals("only while connected", ui(ConnectionState.Off), ui(ConnectionState.Off).with(notice))
    }

    @Test
    fun `a background warning is also shown in proxy mode without a browser check`() {
        val connected = ConnectionState.Connected(
            1_000, Transport.DIRECT, null, AppScope.All, mode = ConnectionMode.PROXY,
        )
        val ui = homeUi(connected, Settings(), AppScope.All, lockdown = false)
        assertFalse(ui.rows.any { it is HomeRow.BrowserCheck })
        assertEquals(ui.rows + HomeRow.Background, ui.with(HomeRow.Background).rows)
    }

    @Test
    fun `a background warning belongs to a live connection service`() {
        assertTrue(ConnectionState.Preparing(holdsTraffic = false).hasLiveService())
        assertTrue(ConnectionState.Connected(1_000, Transport.DIRECT, null, AppScope.All).hasLiveService())
        assertTrue(ConnectionState.Reconnecting(Transport.DIRECT, null).hasLiveService())
        assertFalse(ConnectionState.Off.hasLiveService())
        assertFalse(ConnectionState.NeedsPermission.hasLiveService())
        assertFalse(ConnectionState.Disconnecting.hasLiveService())
        assertFalse(
            ConnectionState.Failed(
                FailReason.INTERNAL, 0, null, 0, holdsTraffic = false,
            ).hasLiveService(),
        )
    }
}
