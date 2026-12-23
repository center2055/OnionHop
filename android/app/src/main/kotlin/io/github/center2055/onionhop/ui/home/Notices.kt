package io.github.center2055.onionhop.ui.home

import io.github.center2055.onionhop.core.update.LatestVersion
import io.github.center2055.onionhop.settings.Settings

/** What Home may have to say while connected, apart from the connection itself. */
data class Notices(val hasFixedPrivateDns: Boolean = false, val newVersion: LatestVersion? = null)

/** Only one at a time, the most important first. The next one comes when the user has dealt with it. */
internal fun Notices.first(settings: Settings, canOfferTile: Boolean): HomeRow? = when {
    hasFixedPrivateDns -> HomeRow.PrivateDns
    newVersion != null && newVersion.versionCode != settings.hiddenVersion -> HomeRow.NewVersion(newVersion)
    canOfferTile && !settings.tileOffered -> HomeRow.TileOffer
    else -> null
}

/** Puts the [notice] in the place of the browser check, so that Home does not grow. */
internal fun HomeUi.with(notice: HomeRow?): HomeUi =
    if (notice == null) this else copy(rows = rows.map { if (it is HomeRow.BrowserCheck) notice else it })

/** After the user has turned down what the [row] says. */
internal fun Settings.without(row: HomeRow): Settings = when (row) {
    HomeRow.TileOffer -> copy(tileOffered = true)
    is HomeRow.NewVersion -> copy(hiddenVersion = row.version.versionCode)
    else -> this
}
