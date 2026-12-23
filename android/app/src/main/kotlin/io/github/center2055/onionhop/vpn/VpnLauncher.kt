package io.github.center2055.onionhop.vpn

import android.content.Context
import android.content.Intent
import android.net.VpnService
import android.os.SystemClock
import io.github.center2055.onionhop.FailReason

/**
 * Starts connections for the screen, the tile and the receivers.
 *
 * Asking Android for the VPN permission has a side effect: it disconnects another VPN. So this happens only when
 * somebody really wants to connect, never to draw something.
 */
class VpnLauncher(private val context: Context, private val connection: ConnectionController) {
    private var askedAt = 0L

    /** Connects, or returns Android's permission dialog to show first. Pass its answer to [onPermissionResult]. */
    fun connect(): Intent? {
        val dialog = VpnService.prepare(context)
        if (dialog == null) {
            start(ConnectTrigger.USER)
        } else {
            askedAt = SystemClock.elapsedRealtime()
            connection.permissionNeeded()
        }
        return dialog
    }

    fun onPermissionResult(granted: Boolean) {
        when {
            // Another VPN may have become the always-on VPN while the dialog was open.
            granted -> if (connect() != null) connection.permissionRefused(FailReason.OTHER_VPN_ALWAYS_ON)
            // Android closes the dialog unseen if another VPN is set to always on, and gives no reason.
            SystemClock.elapsedRealtime() - askedAt < UNSEEN_DIALOG_MILLIS ->
                connection.permissionRefused(FailReason.OTHER_VPN_ALWAYS_ON)
            else -> connection.permissionRefused(FailReason.PERMISSION_DECLINED)
        }
    }

    /**
     * Goes on with the connection after the process or the app was replaced. Does not ask Android for the permission:
     * it is still there unless another VPN has taken over, and that one must stay. Returns false if Android refuses.
     */
    fun resume(): Boolean = try {
        OnionVpnService.start(context)
        connection.connect(ConnectTrigger.SYSTEM)
        true
    } catch (_: IllegalStateException) {
        connection.permissionRefused(FailReason.PERMISSION_DECLINED)
        false
    }

    /** Connects after a restart of the phone. Does nothing if the permission is missing. */
    fun restore() {
        if (VpnService.prepare(context) == null) start(ConnectTrigger.SYSTEM)
    }

    private fun start(trigger: ConnectTrigger) {
        connection.connect(trigger)
        OnionVpnService.start(context)
    }

    private companion object {
        const val UNSEEN_DIALOG_MILLIS = 300L
    }
}
