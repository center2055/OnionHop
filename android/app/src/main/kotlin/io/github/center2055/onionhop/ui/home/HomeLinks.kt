package io.github.center2055.onionhop.ui.home

import android.content.ActivityNotFoundException
import android.content.Context
import android.content.Intent
import android.os.Build
import android.provider.Settings
import androidx.core.net.toUri

// The browser of the user is an app like any other: while connected it goes through Tor if its owner wants that.
private const val TOR_CHECK = "https://check.torproject.org"
private const val DOWNLOADS = "https://github.com/center2055/OnionHop/releases"

internal fun Context.openTorCheck() = open(Intent(Intent.ACTION_VIEW, TOR_CHECK.toUri()))
internal fun Context.openDownloads() = open(Intent(Intent.ACTION_VIEW, DOWNLOADS.toUri()))
internal fun Context.openClockSettings() = open(Intent(Settings.ACTION_DATE_SETTINGS))
internal fun Context.openVpnSettings() = open(Intent(Settings.ACTION_VPN_SETTINGS))

internal fun Context.openInternetSettings() = open(
    Intent(
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) Settings.Panel.ACTION_INTERNET_CONNECTIVITY
        else Settings.ACTION_WIRELESS_SETTINGS,
    ),
)

/** Some phones lack a page of the settings. Their first page is better than nothing. */
private fun Context.open(intent: Intent) {
    try {
        startActivity(intent)
    } catch (_: ActivityNotFoundException) {
        if (intent.action != Intent.ACTION_VIEW) startActivity(Intent(Settings.ACTION_SETTINGS))
    }
}
