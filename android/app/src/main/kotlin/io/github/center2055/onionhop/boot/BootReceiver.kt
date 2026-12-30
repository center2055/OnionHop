package io.github.center2055.onionhop.boot

import android.content.BroadcastReceiver
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import io.github.center2055.onionhop.vpn.ConnectionOwner
import io.github.center2055.onionhop.vpn.VpnLauncher

/**
 * "Connect after restart". The receiver is off until the user turns the setting on, so the setting is stored by
 * Android itself.
 */
class BootReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        if (intent.action != Intent.ACTION_BOOT_COMPLETED) return
        val owner = context.applicationContext as ConnectionOwner
        val pending = goAsync()
        owner.launchInBackground {
            try {
                VpnLauncher(context.applicationContext, owner.connection, owner.settings).restore()
            } finally {
                pending.finish()
            }
        }
    }

    companion object {
        fun isEnabled(context: Context): Boolean =
            context.packageManager.getComponentEnabledSetting(component(context)) ==
                PackageManager.COMPONENT_ENABLED_STATE_ENABLED

        fun setEnabled(context: Context, enabled: Boolean) = context.packageManager.setComponentEnabledSetting(
            component(context),
            if (enabled) {
                PackageManager.COMPONENT_ENABLED_STATE_ENABLED
            } else {
                PackageManager.COMPONENT_ENABLED_STATE_DEFAULT
            },
            PackageManager.DONT_KILL_APP,
        )

        private fun component(context: Context) = ComponentName(context, BootReceiver::class.java)
    }
}

/** An update ends the app and with it the VPN. Android does not reliably bring it back, not even an always-on VPN. */
class AppUpdatedReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        if (intent.action != Intent.ACTION_MY_PACKAGE_REPLACED) return
        val owner = context.applicationContext as ConnectionOwner
        val pending = goAsync()
        owner.launchInBackground {
            try {
                if (owner.connection.wanted) {
                    VpnLauncher(context.applicationContext, owner.connection, owner.settings).resume()
                }
            } finally {
                pending.finish()
            }
        }
    }
}
