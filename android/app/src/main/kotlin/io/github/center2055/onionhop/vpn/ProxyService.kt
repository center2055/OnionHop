package io.github.center2055.onionhop.vpn

import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.os.Build
import android.os.IBinder
import androidx.core.content.ContextCompat
import io.github.center2055.onionhop.FailReason
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.cancel

/**
 * Keeps the process alive and the notification up while Tor only runs the local proxy.
 *
 * It is deliberately a plain [Service], not a VpnService: no VPN permission is needed, Android shows no VPN session,
 * and no TUN can be opened by accident. [ConnectionRun] skips the tunnel in this mode. The VPN service owns the TUN
 * in the two modes that need one, and Android's always-on VPN keeps using it even when the user chose Proxy.
 */
class ProxyService : Service(), ConnectionHost {
    private val owner get() = application as ConnectionOwner
    private val connection by lazy { owner.connection }
    private val scope = CoroutineScope(Dispatchers.Main.immediate)
    private val foreground by lazy {
        val type = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.UPSIDE_DOWN_CAKE) {
            ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE
        } else {
            0
        }
        ConnectionForeground(this, owner, scope, type)
    }

    override val ownPackage: String get() = packageName

    /** There is no TUN here; a Proxy connection never asks this service for one. */
    override val systemVpn: SystemVpn get() = SystemVpn()

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        // First of all: Android ends the app if this comes too late.
        if (!foreground.enterForeground()) {
            connection.permissionRefused(FailReason.INTERNAL)
            stopSelf()
            return START_NOT_STICKY
        }
        RestartService.start(this)
        when (intent?.action) {
            ACTION_HOST -> Unit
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

    override fun release(startId: Int) {
        if (!stopSelfResult(startId)) return
        foreground.stop()
        foreground.showWhatStays()
    }

    override fun onDestroy() {
        RestartService.stop(this)
        connection.serviceGone(this)
        scope.cancel()
        // The collector may have written an outdated state after release() removed the notification.
        foreground.showWhatStays()
        super.onDestroy()
    }

    override fun onBind(intent: Intent?): IBinder? = null

    companion object {
        /** Only asks for the service itself; the controller already knows what to do. */
        private const val ACTION_HOST = "io.github.center2055.onionhop.PROXY_HOST"

        /** The caller has chosen the proxy-only service and the controller is told to connect. */
        internal fun start(context: Context) = ContextCompat.startForegroundService(
            context,
            Intent(context, ProxyService::class.java).setAction(ACTION_HOST),
        )
    }
}
