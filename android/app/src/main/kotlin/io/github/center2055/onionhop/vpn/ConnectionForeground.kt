package io.github.center2055.onionhop.vpn

import android.app.Service
import androidx.core.app.ServiceCompat
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.launch

/**
 * The foreground notification and the notification lifecycle of a connection service.
 *
 * Both the VPN service and the proxy-only service show the same picture of the same [ConnectionController]. This
 * helper only keeps Android's foreground state and the notification in step with it; which service can open a TUN
 * remains the business of the service that owns this helper.
 */
internal class ConnectionForeground(
    private val service: Service,
    private val owner: ConnectionOwner,
    private val scope: CoroutineScope,
    private val type: Int,
) {
    private val connection get() = owner.connection
    private val notification by lazy { StatusNotification(service) }

    /** Puts the notification up before Android would end the process. */
    fun enterForeground(): Boolean = try {
        ServiceCompat.startForeground(
            service,
            StatusNotification.ID,
            notification.build(connection.state.value),
            type,
        )
        true
    } catch (_: SecurityException) {
        false
    } catch (_: IllegalStateException) {
        false
    }

    /** Keeps the notification in step with the connection and the chosen language. */
    fun follow() {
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

    fun stop() = ServiceCompat.stopForeground(service, ServiceCompat.STOP_FOREGROUND_REMOVE)

    /** Once the service is gone, only a failure stays readable. */
    fun showWhatStays() = notification.update(stateWithoutService(connection.state.value))

    private companion object {
        const val NOTIFICATION_INTERVAL_MILLIS = 1_000L

        /** Before Android 13 the chosen language is read from a file, which is written in the background. */
        const val LANGUAGE_SETTLE_MILLIS = 1_000L
    }
}
