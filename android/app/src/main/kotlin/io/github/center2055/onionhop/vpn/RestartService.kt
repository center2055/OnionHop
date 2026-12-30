package io.github.center2055.onionhop.vpn

import android.app.Service
import android.content.Context
import android.content.Intent
import android.os.IBinder

/**
 * Brings the VPN back after Android has ended the process. Android restarts services on its own, but newer versions
 * forget the VPN service: they clean up the lost VPN first and drop its service with it. So this one, which has nothing
 * to do with the VPN, runs beside it.
 */
class RestartService : Service() {
    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        // Only a restart by Android comes without an intent.
        if (intent == null) {
            val owner = application as ConnectionOwner
            owner.launchInBackground {
                val goesOn = owner.connection.wanted &&
                    VpnLauncher(applicationContext, owner.connection, owner.settings).resume()
                if (!goesOn) stopSelf()
            }
        }
        return START_STICKY
    }

    override fun onBind(intent: Intent?): IBinder? = null

    companion object {
        /** Call it while the connection service is in the foreground, because Android refuses it in the background. */
        internal fun start(context: Context) {
            try {
                context.startService(intent(context))
            } catch (_: IllegalStateException) {
                // Then the VPN works all the same, and always-on VPN is the other way to have it restarted.
            }
        }

        internal fun stop(context: Context) {
            context.stopService(intent(context))
        }

        private fun intent(context: Context) = Intent(context, RestartService::class.java)
    }
}
