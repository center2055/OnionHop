package io.github.center2055.onionhop.ui.home

import io.github.center2055.onionhop.ConnectionState
import io.github.center2055.onionhop.core.update.LatestVersion
import io.github.center2055.onionhop.settings.Settings

/** What Home may have to say while connected, apart from the connection itself. */
data class Notices(val newVersion: LatestVersion? = null)

/** Only one at a time, the most important first. The next one comes when the user has dealt with it. */
internal fun Notices.first(
    settings: Settings,
    canOfferTile: Boolean,
    needsBackground: Boolean = false,
): HomeRow? = when {
    needsBackground -> HomeRow.Background
    newVersion != null && newVersion.versionCode != settings.hiddenVersion -> HomeRow.NewVersion(newVersion)
    canOfferTile && !settings.tileOffered -> HomeRow.TileOffer
    else -> null
}

/** Puts the [notice] in the place of the browser check, so that Home does not grow. */
internal fun HomeUi.with(notice: HomeRow?): HomeUi =
    when {
        notice == null -> this
        rows.any { it is HomeRow.BrowserCheck } ->
            copy(rows = rows.map { if (it is HomeRow.BrowserCheck) notice else it })
        // Proxy-only has no browser check, but a warning about the background must be seen all the same.
        notice is HomeRow.Background -> copy(rows = rows + notice)
        else -> this
    }

/** Whether the connection service is doing work that the phone may stop while the app is in the background. */
internal fun ConnectionState.hasLiveService(): Boolean = when (this) {
    ConnectionState.Off, ConnectionState.NeedsPermission, ConnectionState.Disconnecting, is ConnectionState.Failed -> false
    else -> true
}

/** After the user has turned down what the [row] says. */
internal fun Settings.without(row: HomeRow): Settings = when (row) {
    HomeRow.TileOffer -> copy(tileOffered = true)
    is HomeRow.NewVersion -> copy(hiddenVersion = row.version.versionCode)
    else -> this
}
