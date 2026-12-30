package io.github.center2055.onionhop.vpn

import android.annotation.SuppressLint
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.net.VpnService
import android.os.Build
import androidx.core.content.ContextCompat
import io.github.center2055.onionhop.AppActivity
import io.github.center2055.onionhop.FailReason
import io.github.center2055.onionhop.look.appLook
import io.github.center2055.onionhop.settings.SettingsStore
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.Flow

/** The application implements this. The connection belongs to the process, not to one service instance. */
interface ConnectionOwner {
    val connection: ConnectionController

    /** The saved settings, which also tell which kind of service a connection needs. */
    val settings: SettingsStore

    /** Emits when the texts outside the app's screens may have to be written again in another language. */
    val languageChanges: Flow<Unit>

    /**
     * Runs work that outlives a broadcast, such as starting a connection. The process scope keeps it alive until
     * the receiver has reported that it is done.
     */
    fun launchInBackground(block: suspend () -> Unit)
}

/** Keeps the process in the foreground and gives the connection its VPN interface. All decisions are made elsewhere. */
class OnionVpnService : VpnService(), TunnelHost {
    private val owner get() = application as ConnectionOwner
    private val connection by lazy { owner.connection }
    private val scope = CoroutineScope(Dispatchers.Main.immediate)
    private val foreground by lazy {
        @SuppressLint("InlinedApi")
        val type = ServiceInfo.FOREGROUND_SERVICE_TYPE_SYSTEM_EXEMPTED
        ConnectionForeground(this, owner, scope, type)
    }

    override val ownPackage: String get() = packageName
    override val systemVpn: SystemVpn
        get() = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) SystemVpn(isAlwaysOn, isLockdownEnabled) else SystemVpn()

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        // First of all: Android ends the app if this comes too late.
        if (!foreground.enterForeground()) {
            connection.permissionRefused(FailReason.PERMISSION_DECLINED)
            stopSelf()
            return START_NOT_STICKY
        }
        RestartService.start(this)
        when (intent?.action) {
            ACTION_HOST -> Unit
            SERVICE_INTERFACE -> connection.connect(ConnectTrigger.SYSTEM) // always-on VPN
            // Android restarts the service without an action after it ended the process.
            null -> if (connection.wanted) connection.connect(ConnectTrigger.SYSTEM)
        }
        connection.serviceStarted(this, startId)
        return START_STICKY
    }

    override fun onCreate() {
        super.onCreate()
        foreground.follow()
    }

    override fun establish(spec: TunnelSpec): Established {
        val name = ContextCompat.getContextForLanguage(this).getString(appLook().title)
        // Not by the icon of today: the user may choose another one while this interface is open.
        val openApp = Intent(this, AppActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        return Builder().establish(spec, name, PendingIntent.getActivity(this, 0, openApp, PendingIntent.FLAG_IMMUTABLE))
    }

    override fun release(startId: Int) {
        if (!stopSelfResult(startId)) return
        foreground.stop()
        foreground.showWhatStays()
    }

    override fun onRevoke() = connection.revoked()

    override fun onDestroy() {
        RestartService.stop(this)
        connection.serviceGone(this)
        scope.cancel()
        // The collector may have written an outdated state after release() removed the notification.
        foreground.showWhatStays()
        super.onDestroy()
    }

    companion object {
        /** Only asks for the service itself; what to do has been told to the [ConnectionController]. */
        private const val ACTION_HOST = "io.github.center2055.onionhop.HOST"

        /** The caller has checked the VPN permission. */
        internal fun start(context: Context) =
            ContextCompat.startForegroundService(context, intent(context, ACTION_HOST))

        private fun intent(context: Context, action: String) =
            Intent(context, OnionVpnService::class.java).setAction(action)
    }
}
