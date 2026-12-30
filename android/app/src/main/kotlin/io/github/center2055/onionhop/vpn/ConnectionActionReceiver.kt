package io.github.center2055.onionhop.vpn

import android.app.KeyguardManager
import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.os.Build

/**
 * The buttons in the connection notification.
 *
 * They must work whichever service currently owns the connection, so they do not start a service directly. A retry
 * asks [VpnLauncher] for the current mode and therefore never opens the VPN permission question in Proxy mode.
 */
class ConnectionActionReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        val owner = context.applicationContext as ConnectionOwner
        when (intent.action) {
            ACTION_DISCONNECT -> if (!isTappedOnLockedPhone(context)) owner.connection.disconnect()
            ACTION_NEW_IDENTITY -> if (!isTappedOnLockedPhone(context)) owner.connection.newIdentity()
            ACTION_TRY_AGAIN -> {
                val pending = goAsync()
                owner.launchInBackground {
                    try {
                        VpnLauncher(context.applicationContext, owner.connection, owner.settings).tryAgain()
                    } finally {
                        pending.finish()
                    }
                }
            }
        }
    }

    /** Since Android 12 the notification itself asks to unlock the phone. */
    private fun isTappedOnLockedPhone(context: Context): Boolean = Build.VERSION.SDK_INT < Build.VERSION_CODES.S &&
        context.getSystemService(KeyguardManager::class.java).isDeviceLocked

    companion object {
        internal const val ACTION_DISCONNECT = "io.github.center2055.onionhop.action.DISCONNECT"
        internal const val ACTION_TRY_AGAIN = "io.github.center2055.onionhop.action.TRY_AGAIN"
        internal const val ACTION_NEW_IDENTITY = "io.github.center2055.onionhop.action.NEW_IDENTITY"

        internal fun pendingIntent(context: Context, action: String): PendingIntent = PendingIntent.getBroadcast(
            context,
            0,
            Intent(context, ConnectionActionReceiver::class.java).setAction(action),
            PendingIntent.FLAG_IMMUTABLE,
        )
    }
}
