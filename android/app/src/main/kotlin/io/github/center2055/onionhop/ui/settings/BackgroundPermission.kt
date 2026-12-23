package io.github.center2055.onionhop.ui.settings

import android.annotation.SuppressLint
import android.content.Context
import android.content.Intent
import android.os.PowerManager
import android.provider.Settings.ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS
import android.provider.Settings.ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS
import androidx.core.net.toUri
import io.github.center2055.onionhop.ui.tryToOpen

/** Whether the user has told Android not to stop OnionHop to save battery. */
internal fun Context.mayRunInBackground(): Boolean =
    getSystemService(PowerManager::class.java).isIgnoringBatteryOptimizations(packageName)

/** False on phones that have neither Android's question nor its list of apps. */
internal fun Context.canAskToRunInBackground(): Boolean =
    listOf(batteryQuestion(), batteryList).any { it.resolveActivity(packageManager) != null }

/** Android answers its question unseen once the app is allowed. Its list is where the user can take that back. */
internal fun Context.askToRunInBackground() {
    if (mayRunInBackground() || !tryToOpen(batteryQuestion())) tryToOpen(batteryList)
}

@SuppressLint("BatteryLife") // a VPN that is stopped in the background leaves apps offline or without Tor
private fun Context.batteryQuestion() =
    Intent(ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS, "package:$packageName".toUri())

private val batteryList get() = Intent(ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS)
