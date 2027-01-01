package io.github.center2055.onionhop.vpn

import androidx.annotation.StringRes
import io.github.center2055.onionhop.AppScope
import io.github.center2055.onionhop.ConnectionState
import io.github.center2055.onionhop.FailReason
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.vpn.NotificationText.StopAction

/** What the notification says, without Android, so that every state can be tested in one table. */
internal data class NotificationText(
    @StringRes val title: Int,
    val detail: Detail? = null,
    val percent: Int? = null,
    val stopAction: StopAction? = null,
    val offersNewIdentity: Boolean = false,
    val offersTryAgain: Boolean = false,
) {
    sealed interface Detail {
        data class Text(@StringRes val id: Int) : Detail
        data class Attempt(val transport: Transport, val number: Int, val count: Int) : Detail
        data class Exit(val countryCode: String) : Detail

        /** The public proxy port another app holds, so the user knows what to free. */
        data class Port(val port: Int) : Detail
    }

    enum class StopAction(@StringRes val label: Int) {
        CANCEL(R.string.notification_action_cancel),
        DISCONNECT(R.string.notification_action_disconnect),

        /** Either of them, for an app that is hidden. */
        STOP(R.string.hidden_action_stop),
    }
}

/** Null if there is nothing to show. */
internal fun notificationText(state: ConnectionState): NotificationText? = when (state) {
    ConnectionState.Off, ConnectionState.NeedsPermission -> null
    is ConnectionState.Preparing -> connecting(R.string.notification_preparing)
    is ConnectionState.Connecting -> NotificationText(
        title = R.string.notification_connecting,
        detail = NotificationText.Detail.Attempt(state.transport, state.attempt, state.attempts),
        percent = state.bootstrap.percent,
        stopAction = StopAction.CANCEL,
    )
    is ConnectionState.Checking -> connecting(R.string.notification_checking)
    is ConnectionState.Connected if state.namesBlocked -> NotificationText(
        title = R.string.home_private_dns,
        detail = text(R.string.home_private_dns_hint),
        stopAction = StopAction.DISCONNECT,
        offersNewIdentity = true,
    )
    is ConnectionState.Connected -> NotificationText(
        title = R.string.notification_connected,
        detail = state.exit?.countryCode?.let(NotificationText.Detail::Exit) ?: text(
            if (state.mode.usesVpn) scopeText(state.scope) else R.string.notification_proxy_ready,
        ),
        stopAction = StopAction.DISCONNECT,
        offersNewIdentity = true,
    )
    is ConnectionState.Reconnecting -> NotificationText(
        title = R.string.notification_reconnecting,
        detail = text(
            if (state.mode.usesVpn) R.string.notification_blocked else R.string.notification_proxy_reconnecting,
        ),
        percent = state.bootstrap?.percent,
        stopAction = StopAction.DISCONNECT,
    )
    is ConnectionState.NoInternet -> NotificationText(
        title = R.string.notification_no_internet,
        detail = text(
            if (state.holdsTraffic) R.string.notification_waits_blocked else R.string.notification_waits_for_internet,
        ),
        stopAction = if (state.holdsTraffic) StopAction.DISCONNECT else StopAction.CANCEL,
    )
    is ConnectionState.Failed -> failed(state)
    ConnectionState.Disconnecting -> NotificationText(R.string.notification_disconnecting)
}

/**
 * The same in an app that is hidden and called [name]: not a word about a connection, Tor or a country. Everything that
 * has to do with the traffic of the apps can still be stopped.
 */
internal fun hiddenNotificationText(state: ConnectionState, @StringRes name: Int): NotificationText? =
    notificationText(state)?.let { open ->
        NotificationText(
            title = name,
            detail = text(hiddenDetail(state)),
            percent = open.percent,
            stopAction = open.stopAction?.let { StopAction.STOP },
            offersTryAgain = open.offersTryAgain,
        )
    }

@StringRes
private fun hiddenDetail(state: ConnectionState): Int = when (state) {
    is ConnectionState.Connected if state.namesBlocked -> R.string.hidden_problem
    is ConnectionState.Connected -> R.string.hidden_running
    is ConnectionState.NoInternet -> R.string.notification_no_internet
    is ConnectionState.Failed ->
        if (state.reason == FailReason.VPN_TURNED_OFF) R.string.hidden_stopped else R.string.hidden_problem
    else -> R.string.hidden_busy
}

/** Once the service has ended, only a failure stays readable. */
internal fun stateWithoutService(state: ConnectionState): ConnectionState =
    if (state is ConnectionState.Failed && !state.holdsTraffic) state else ConnectionState.Off

private fun connecting(@StringRes detail: Int) = NotificationText(
    title = R.string.notification_connecting,
    detail = text(detail),
    stopAction = StopAction.CANCEL,
)

private fun failed(state: ConnectionState.Failed) = when {
    state.reason == FailReason.VPN_TURNED_OFF ->
        NotificationText(R.string.notification_disconnected, text(R.string.notification_turned_off))
    state.reason == FailReason.PROXY_PORT_TAKEN -> NotificationText(
        title = R.string.notification_failed,
        detail = state.proxyPort?.let(NotificationText.Detail::Port) ?: text(R.string.notification_failed_open),
        stopAction = if (state.holdsTraffic) StopAction.DISCONNECT else null,
        offersTryAgain = true,
    )
    state.holdsTraffic -> NotificationText(
        title = R.string.notification_failed,
        detail = text(R.string.notification_failed_blocked),
        stopAction = StopAction.DISCONNECT,
        offersTryAgain = canTryAgain(state.reason),
    )
    else -> NotificationText(
        title = R.string.notification_failed,
        detail = text(R.string.notification_failed_open),
        offersTryAgain = canTryAgain(state.reason),
    )
}

/** Not where the app has to show something first, or where every try ends the same way. */
private fun canTryAgain(reason: FailReason) = when (reason) {
    FailReason.PERMISSION_DECLINED, FailReason.OTHER_VPN_ALWAYS_ON, FailReason.WRONG_APP_FILE -> false
    else -> true
}

@StringRes
private fun scopeText(scope: AppScope): Int = when (scope) {
    AppScope.All -> R.string.notification_all_apps
    is AppScope.Only -> R.string.notification_some_apps
    is AppScope.Except -> R.string.notification_most_apps
}

private fun text(@StringRes id: Int) = NotificationText.Detail.Text(id)
