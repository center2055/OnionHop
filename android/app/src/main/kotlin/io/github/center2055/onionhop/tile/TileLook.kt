package io.github.center2055.onionhop.tile

import androidx.annotation.StringRes
import io.github.center2055.onionhop.ConnectionState
import io.github.center2055.onionhop.FailReason
import io.github.center2055.onionhop.R

/** What the tile shows and does, without Android, so that every state can be tested in one table. */
internal data class TileLook(
    val isOn: Boolean,
    @StringRes val text: Int,
    val onTap: Tap,
    /** Goes in place of [text] if it is known. */
    val exitCountry: String? = null,
) {
    enum class Tap { CONNECT, DISCONNECT, OPEN_APP, NOTHING }
}

internal fun tileLook(state: ConnectionState): TileLook = when (state) {
    ConnectionState.Off -> off
    ConnectionState.NeedsPermission -> TileLook(false, R.string.tile_needs_permission, TileLook.Tap.OPEN_APP)
    is ConnectionState.Preparing, is ConnectionState.Connecting, is ConnectionState.Checking ->
        TileLook(true, R.string.tile_connecting, TileLook.Tap.DISCONNECT)
    is ConnectionState.Connected if state.namesBlocked -> blocked
    is ConnectionState.Connected ->
        TileLook(true, R.string.tile_on, TileLook.Tap.DISCONNECT, state.exit?.countryCode)
    is ConnectionState.Reconnecting -> blocked
    is ConnectionState.NoInternet -> TileLook(
        isOn = true,
        text = R.string.tile_no_internet,
        onTap = if (state.holdsTraffic) TileLook.Tap.OPEN_APP else TileLook.Tap.DISCONNECT,
    )
    is ConnectionState.Failed -> when {
        state.reason == FailReason.VPN_TURNED_OFF -> off
        state.holdsTraffic -> blocked
        else -> TileLook(false, R.string.tile_failed, TileLook.Tap.OPEN_APP)
    }
    ConnectionState.Disconnecting -> TileLook(false, R.string.tile_disconnecting, TileLook.Tap.NOTHING)
}

private val off = TileLook(false, R.string.tile_off, TileLook.Tap.CONNECT)

/** Disconnecting would let traffic out, so the user should see first what is going on. */
private val blocked = TileLook(true, R.string.tile_blocked, TileLook.Tap.OPEN_APP)
