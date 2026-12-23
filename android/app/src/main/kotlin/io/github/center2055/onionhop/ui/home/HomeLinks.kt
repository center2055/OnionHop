package io.github.center2055.onionhop.ui.home

import android.content.Context
import android.content.Intent
import android.os.Build
import android.provider.Settings
import io.github.center2055.onionhop.ui.tryToBrowse
import io.github.center2055.onionhop.ui.tryToOpen

// The browser of the user is an app like any other: while connected it goes through Tor if its owner wants that.
private const val TOR_CHECK = "https://check.torproject.org"
internal const val DOWNLOADS = "https://github.com/center2055/OnionHop/releases?q=android"

internal fun Context.openTorCheck() = tryToBrowse(TOR_CHECK)
internal fun Context.openDownloads() = tryToBrowse(DOWNLOADS)
internal fun Context.openClockSettings() = openSettings(Intent(Settings.ACTION_DATE_SETTINGS))
internal fun Context.openVpnSettings() = openSettings(Intent(Settings.ACTION_VPN_SETTINGS))

internal fun Context.openInternetSettings() = openSettings(
    Intent(
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) Settings.Panel.ACTION_INTERNET_CONNECTIVITY
        else Settings.ACTION_WIRELESS_SETTINGS,
    ),
)

/** Unlike [openInternetSettings] this is a whole page, because the way to Private DNS starts there. */
internal fun Context.openNetworkSettings() = openSettings(Intent(Settings.ACTION_WIRELESS_SETTINGS))

/** Some phones lack a page of the settings. Their first page is better than nothing. */
private fun Context.openSettings(intent: Intent) {
    if (!tryToOpen(intent)) tryToOpen(Intent(Settings.ACTION_SETTINGS))
}
