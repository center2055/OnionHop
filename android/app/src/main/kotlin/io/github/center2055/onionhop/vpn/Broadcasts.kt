package io.github.center2055.onionhop.vpn

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.content.pm.PackageManager
import androidx.core.content.ContextCompat
import kotlinx.coroutines.channels.awaitClose
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.callbackFlow
import kotlinx.coroutines.flow.conflate

/** Listens to Android and to this app, not to others. [onReceive] runs before Android considers the message read. */
internal fun Context.broadcasts(filter: IntentFilter, onReceive: () -> Unit = {}): Flow<Unit> = callbackFlow {
    val receiver = object : BroadcastReceiver() {
        override fun onReceive(context: Context, intent: Intent) {
            onReceive()
            trySend(Unit)
        }
    }
    ContextCompat.registerReceiver(this@broadcasts, receiver, filter, ContextCompat.RECEIVER_NOT_EXPORTED)
    awaitClose { unregisterReceiver(receiver) }
}.conflate()

/** Emits after an app was installed or updated. */
internal fun Context.appInstalls(): Flow<Unit> =
    broadcasts(IntentFilter(Intent.ACTION_PACKAGE_ADDED).apply { addDataScheme("package") })

/** The id under which Android runs an app, or null if it is not installed. */
internal fun PackageManager.uidOf(packageName: String): Int? = try {
    getApplicationInfo(packageName, 0).uid
} catch (_: PackageManager.NameNotFoundException) {
    null
}
