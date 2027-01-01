package io.github.center2055.onionhop.vpn

import android.content.Context
import android.content.Intent
import android.net.VpnService
import android.os.SystemClock
import io.github.center2055.onionhop.FailReason
import io.github.center2055.onionhop.settings.ConnectionMode
import io.github.center2055.onionhop.settings.SettingsStore
import kotlinx.coroutines.flow.first

/**
 * Whether a connection needs the VPN service, and with it the VPN permission.
 *
 * Proxy-only is the one mode that can run without a TUN. Android's always-on VPN for this app still demands one,
 * but then the permission has already been granted.
 */
internal fun requiresVpnService(mode: ConnectionMode, alwaysOnVpn: Boolean): Boolean = mode.usesVpn || alwaysOnVpn

/**
 * Whether [read] says that this app is Android's always-on VPN, or null when Android does not let an app read that
 * setting. Since Android 12 hidden settings keys throw [SecurityException] for apps targeting 31 or newer.
 */
internal fun alwaysOnVpnFrom(read: () -> String?, ownPackage: String): Boolean? = try {
    read() == ownPackage
} catch (_: RuntimeException) {
    null
}

/**
 * Starts connections for the screen, the tile, the notification and the receivers.
 *
 * Asking Android for the VPN permission has a side effect: it disconnects another VPN. So this happens only when
 * somebody really wants to connect in a mode with a TUN, never for a proxy-only connection. Proxy-only connections
 * are hosted by [ProxyService], a plain service that needs no VPN permission.
 */
class VpnLauncher(
    private val context: Context,
    private val connection: ConnectionController,
    private val settings: SettingsStore,
) {
    private var askedAt = 0L

    /** Connects, or returns Android's permission dialog to show first. Pass its answer to [onPermissionResult]. */
    suspend fun connect(): Intent? {
        val withVpn = usesVpnService()
        if (withVpn) {
            val dialog = VpnService.prepare(context)
            if (dialog != null) {
                askedAt = SystemClock.elapsedRealtime()
                connection.permissionNeeded()
                return dialog
            }
        }
        startOrFail(ConnectTrigger.USER, withVpn)
        return null
    }

    suspend fun onPermissionResult(granted: Boolean) {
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
     * Connects after Android restarted the process. Does not ask Android for the permission: it is still there
     * unless another VPN has taken over, and that one must stay. Returns false if the service cannot be started.
     */
    suspend fun resume(): Boolean {
        val withVpn = usesVpnService()
        return startOrFail(ConnectTrigger.SYSTEM, withVpn)
    }

    /** Connects after a restart of the phone. Does nothing if the permission a VPN connection needs is missing. */
    suspend fun restore() {
        val withVpn = usesVpnService()
        if (withVpn && VpnService.prepare(context) != null) return
        startOrFail(ConnectTrigger.SYSTEM, withVpn)
    }

    /**
     * The Try again button of the notification. Unlike the screen it cannot show Android's question, so a missing
     * VPN permission ends the attempt; Proxy mode never needs that permission.
     */
    suspend fun tryAgain(): Boolean {
        val withVpn = usesVpnService()
        if (withVpn && VpnService.prepare(context) != null) {
            connection.permissionRefused(FailReason.PERMISSION_DECLINED)
            return false
        }
        return startOrFail(ConnectTrigger.USER, withVpn)
    }

    private suspend fun usesVpnService(): Boolean {
        val system = connection.systemVpn.value
        // Always-on VPN for this app is already running as OnionVpnService, which knows that state itself.
        val alwaysOn = isAlwaysOnVpn(context) ?: (system.alwaysOn || system.lockdown)
        return requiresVpnService(settings.loaded.first().mode, alwaysOn)
    }

    private fun start(trigger: ConnectTrigger, withVpn: Boolean) {
        connection.connect(trigger)
        if (withVpn) OnionVpnService.start(context) else ProxyService.start(context)
    }

    /** Android can refuse a foreground service from the background. The failure must show, not crash the process. */
    private fun startOrFail(trigger: ConnectTrigger, withVpn: Boolean): Boolean = try {
        start(trigger, withVpn)
        true
    } catch (_: IllegalStateException) {
        connection.permissionRefused(if (withVpn) FailReason.PERMISSION_DECLINED else FailReason.INTERNAL)
        false
    }

    /** Android's always-on choice, or null where Android hides that setting from apps (12 and newer). */
    private fun isAlwaysOnVpn(context: Context): Boolean? {
        val read = { android.provider.Settings.Secure.getString(context.contentResolver, ALWAYS_ON_VPN_APP) }
        return alwaysOnVpnFrom(read, context.packageName)
    }

    private companion object {
        const val UNSEEN_DIALOG_MILLIS = 300L
        const val ALWAYS_ON_VPN_APP = "always_on_vpn_app"
    }
}
