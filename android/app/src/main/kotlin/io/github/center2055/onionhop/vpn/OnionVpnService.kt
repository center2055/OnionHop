package io.github.center2055.onionhop.vpn

import android.annotation.SuppressLint
import android.app.KeyguardManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.net.VpnService
import android.os.Build
import androidx.core.app.ServiceCompat
import androidx.core.content.ContextCompat
import io.github.center2055.onionhop.AppActivity
import io.github.center2055.onionhop.FailReason
import io.github.center2055.onionhop.look.appLook
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.launch

/** The application implements this. The connection belongs to the process, not to one service instance. */
interface ConnectionOwner {
    val connection: ConnectionController

    /** Emits when the texts outside the app's screens may have to be written again in another language. */
    val languageChanges: Flow<Unit>
}

/** Keeps the process in the foreground and gives the connection its VPN interface. All decisions are made elsewhere. */
class OnionVpnService : VpnService(), TunnelHost {
    private val owner get() = application as ConnectionOwner
    private val connection by lazy { owner.connection }
    private val notification by lazy { StatusNotification(this) }
    private val scope = CoroutineScope(Dispatchers.Main.immediate)

    override val ownPackage: String get() = packageName
    override val systemVpn: SystemVpn
        get() = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) SystemVpn(isAlwaysOn, isLockdownEnabled) else SystemVpn()

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        // First of all: Android ends the app if this comes too late.
        if (!enterForeground()) {
            connection.permissionRefused(FailReason.PERMISSION_DECLINED)
            stopSelf()
            return START_NOT_STICKY
        }
        RestartService.start(this)
        when (intent?.action) {
            ACTION_HOST -> Unit
            ACTION_DISCONNECT -> if (!isTappedOnLockedPhone()) connection.disconnect()
            ACTION_TRY_AGAIN -> if (!isTappedOnLockedPhone()) tryAgain()
            ACTION_NEW_IDENTITY -> connection.newIdentity()
            SERVICE_INTERFACE -> connection.connect(ConnectTrigger.SYSTEM) // always-on VPN
            // Android restarts the service without an action after it ended the process.
            null -> if (connection.wanted) connection.connect(ConnectTrigger.SYSTEM)
        }
        connection.serviceStarted(this, startId)
        return START_STICKY
    }

    /** Android's permission dialog needs a screen, so without the permission only the app can go on. */
    private fun tryAgain() {
        if (prepare(this) == null) {
            connection.connect(ConnectTrigger.USER)
        } else {
            connection.permissionRefused(FailReason.PERMISSION_DECLINED)
        }
    }

    /** Since Android 12 the button itself asks to unlock the phone. */
    private fun isTappedOnLockedPhone(): Boolean = Build.VERSION.SDK_INT < Build.VERSION_CODES.S &&
        getSystemService(KeyguardManager::class.java).isDeviceLocked

    @SuppressLint("InlinedApi") // ServiceCompat drops the type where Android does not know it
    private fun enterForeground(): Boolean = try {
        ServiceCompat.startForeground(
            this,
            StatusNotification.ID,
            notification.build(connection.state.value),
            ServiceInfo.FOREGROUND_SERVICE_TYPE_SYSTEM_EXEMPTED,
        )
        true
    } catch (_: SecurityException) { // the VPN permission is gone
        false
    } catch (_: IllegalStateException) { // Android refuses a start from the background
        false
    }

    override fun onCreate() {
        super.onCreate()
        scope.launch {
            connection.state.collect {
                notification.update(it)
                delay(NOTIFICATION_INTERVAL_MILLIS)
            }
        }
        scope.launch {
            owner.languageChanges.collectLatest {
                delay(LANGUAGE_SETTLE_MILLIS)
                notification.nameChannel()
                notification.update(connection.state.value)
            }
        }
    }

    override fun establish(spec: TunnelSpec): Established {
        val name = ContextCompat.getContextForLanguage(this).getString(appLook().title)
        // Not by the icon of today: the user may choose another one while this interface is open.
        val openApp = Intent(this, AppActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        return Builder().establish(spec, name, PendingIntent.getActivity(this, 0, openApp, PendingIntent.FLAG_IMMUTABLE))
    }

    override fun release(startId: Int) {
        if (!stopSelfResult(startId)) return
        ServiceCompat.stopForeground(this, ServiceCompat.STOP_FOREGROUND_REMOVE)
        showWhatStays()
    }

    private fun showWhatStays() = notification.update(stateWithoutService(connection.state.value))

    override fun onRevoke() = connection.revoked()

    override fun onDestroy() {
        RestartService.stop(this)
        connection.serviceGone(this)
        scope.cancel()
        // The collector may have written an outdated state after release() removed the notification.
        showWhatStays()
        super.onDestroy()
    }

    companion object {
        /** Only asks for the service itself; what to do has been told to the [ConnectionController]. */
        private const val ACTION_HOST = "io.github.center2055.onionhop.HOST"
        private const val ACTION_DISCONNECT = "io.github.center2055.onionhop.DISCONNECT"
        private const val ACTION_TRY_AGAIN = "io.github.center2055.onionhop.TRY_AGAIN"
        private const val ACTION_NEW_IDENTITY = "io.github.center2055.onionhop.NEW_IDENTITY"
        private const val NOTIFICATION_INTERVAL_MILLIS = 1_000L

        /** Before Android 13 the chosen language is read from a file, which is written in the background. */
        private const val LANGUAGE_SETTLE_MILLIS = 1_000L

        /** The caller has checked the VPN permission. */
        internal fun start(context: Context) =
            ContextCompat.startForegroundService(context, intent(context, ACTION_HOST))

        internal fun disconnectIntent(context: Context) = pendingIntent(context, ACTION_DISCONNECT)
        internal fun tryAgainIntent(context: Context) = pendingIntent(context, ACTION_TRY_AGAIN)
        internal fun newIdentityIntent(context: Context) = pendingIntent(context, ACTION_NEW_IDENTITY)

        private fun intent(context: Context, action: String) =
            Intent(context, OnionVpnService::class.java).setAction(action)

        private fun pendingIntent(context: Context, action: String): PendingIntent =
            PendingIntent.getForegroundService(context, 0, intent(context, action), PendingIntent.FLAG_IMMUTABLE)
    }
}
