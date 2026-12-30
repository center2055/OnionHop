package io.github.center2055.onionhop.vpn

import android.app.Notification
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import androidx.annotation.StringRes
import androidx.core.app.NotificationChannelCompat
import androidx.core.app.NotificationCompat
import androidx.core.app.NotificationManagerCompat
import androidx.core.content.ContextCompat
import io.github.center2055.onionhop.ConnectionState
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.countryName
import io.github.center2055.onionhop.label
import io.github.center2055.onionhop.look.AppLook
import io.github.center2055.onionhop.look.appLook
import io.github.center2055.onionhop.look.openAppIntent

/**
 * The one notification of the VPN service. Without the notification permission Android just does not show it. It follows
 * the icon and the name that the user has chosen for the app.
 */
internal class StatusNotification(private val context: Context) {
    private val manager = context.getSystemService(NotificationManager::class.java)

    /** Follows the language chosen in the app, which a service does not get by itself before Android 13. */
    private val words: Context get() = ContextCompat.getContextForLanguage(context)

    private val look: AppLook get() = context.appLook()

    init {
        nameChannel()
    }

    /** Creates the channel, or changes its name to the current language and [look]. */
    fun nameChannel() {
        val channel = NotificationChannelCompat.Builder(CHANNEL, NotificationManagerCompat.IMPORTANCE_LOW)
            .setName(words.getString(if (look.isHidden) R.string.hidden_channel else R.string.notification_channel))
            .setShowBadge(false)
            .build()
        NotificationManagerCompat.from(context).createNotificationChannel(channel)
    }

    fun update(state: ConnectionState) {
        val text = textOf(state)
        if (text == null) manager.cancel(ID) else manager.notify(ID, build(text, isOngoing(state)))
    }

    /** The service must show something from its first moment, even before the state says anything. */
    fun build(state: ConnectionState): Notification = build(
        textOf(state) ?: NotificationText(if (look.isHidden) look.title else R.string.notification_connecting),
        isOngoing(state),
    )

    private fun textOf(state: ConnectionState): NotificationText? {
        val look = look
        return if (look.isHidden) hiddenNotificationText(state, look.title) else notificationText(state)
    }

    private fun build(text: NotificationText, ongoing: Boolean): Notification {
        val look = look
        val openApp = PendingIntent.getActivity(context, 0, context.openAppIntent(), PendingIntent.FLAG_IMMUTABLE)
        val builder = NotificationCompat.Builder(context, CHANNEL)
            .setSmallIcon(look.smallIcon)
            .setContentTitle(words.getString(text.title))
            .setContentText(text.detail?.let(::describe))
            .setContentIntent(openApp)
            .setCategory(NotificationCompat.CATEGORY_SERVICE)
            .setForegroundServiceBehavior(NotificationCompat.FOREGROUND_SERVICE_IMMEDIATE)
            .setOnlyAlertOnce(true)
            .setShowWhen(false)
            .setOngoing(ongoing)
            .setAutoCancel(!ongoing)
            // Hidden means not on the lock screen at all, where everybody sees it. Android would add our name there.
            .setVisibility(if (look.isHidden) NotificationCompat.VISIBILITY_SECRET else NotificationCompat.VISIBILITY_PRIVATE)
            .setPublicVersion(publicVersion(text))
        text.percent?.let { builder.setProgress(100, it, false) }
        if (text.offersTryAgain) {
            val label = R.string.notification_action_try_again
            builder.addAction(ownerAction(label, ConnectionActionReceiver.pendingIntent(context, ConnectionActionReceiver.ACTION_TRY_AGAIN)))
        }
        text.stopAction?.let {
            builder.addAction(ownerAction(it.label, ConnectionActionReceiver.pendingIntent(context, ConnectionActionReceiver.ACTION_DISCONNECT)))
        }
        if (text.offersNewIdentity) {
            val label = words.getString(R.string.notification_action_new_identity)
            builder.addAction(0, label, ConnectionActionReceiver.pendingIntent(context, ConnectionActionReceiver.ACTION_NEW_IDENTITY))
        }
        return builder.build()
    }

    /**
     * Nobody else who holds the locked phone should be able to turn Tor on or off. Android 12 and newer obey this, and
     * before that the service checks it.
     */
    private fun ownerAction(@StringRes label: Int, intent: PendingIntent): NotificationCompat.Action =
        NotificationCompat.Action.Builder(0, words.getString(label), intent).setAuthenticationRequired(true).build()

    /** For the lock screen of people who hide private content there: no country, no way into Tor. */
    private fun publicVersion(text: NotificationText): Notification = NotificationCompat.Builder(context, CHANNEL)
        .setSmallIcon(R.drawable.ic_stat_onion)
        .setContentTitle(words.getString(text.title))
        .build()

    private fun describe(detail: NotificationText.Detail): String = when (detail) {
        is NotificationText.Detail.Text -> words.getString(detail.id)
        is NotificationText.Detail.Attempt -> words.getString(
            R.string.notification_attempt, words.getString(detail.transport.label), detail.number, detail.count,
        )
        is NotificationText.Detail.Exit ->
            words.getString(R.string.notification_exit, words.countryName(detail.countryCode))
        is NotificationText.Detail.Port ->
            words.getString(R.string.notification_proxy_port_taken, detail.port)
    }

    private fun isOngoing(state: ConnectionState) = state !is ConnectionState.Failed || state.holdsTraffic

    companion object {
        const val ID = 1
        private const val CHANNEL = "connection"
    }
}
