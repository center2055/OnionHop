package io.github.center2055.onionhop.ui

import android.content.ActivityNotFoundException
import android.content.Context
import android.content.Intent
import androidx.core.net.toUri

/** False if this phone has no app or no settings page for the [intent]. */
internal fun Context.tryToOpen(intent: Intent): Boolean = try {
    startActivity(intent)
    true
} catch (_: ActivityNotFoundException) {
    false
}

internal fun Context.tryToBrowse(address: String): Boolean = tryToOpen(Intent(Intent.ACTION_VIEW, address.toUri()))
