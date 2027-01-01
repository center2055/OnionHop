package io.github.center2055.onionhop.vpn

import io.github.center2055.onionhop.AppScope
import io.github.center2055.onionhop.ConnectionState
import io.github.center2055.onionhop.ExitInfo
import io.github.center2055.onionhop.FailReason
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.core.Bootstrap
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.settings.ConnectionMode
import io.github.center2055.onionhop.vpn.NotificationText.Detail
import io.github.center2055.onionhop.vpn.NotificationText.StopAction
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class NotificationTextTest {
    @Test
    fun `nothing is shown while nothing runs`() {
        assertNull(notificationText(ConnectionState.Off))
        assertNull(notificationText(ConnectionState.NeedsPermission))
    }

    @Test
    fun `connecting shows the way and can be cancelled`() {
        val state = ConnectionState.Connecting(Transport.SNOWFLAKE, 2, 4, Bootstrap(46, "conn"), null, false)
        assertEquals(
            NotificationText(
                R.string.notification_connecting, Detail.Attempt(Transport.SNOWFLAKE, 2, 4), 46, StopAction.CANCEL,
            ),
            notificationText(state),
        )
    }

    @Test
    fun `connected shows the exit country, or what is protected until it is known`() {
        fun connected(exit: ExitInfo?, scope: AppScope = AppScope.All) =
            notificationText(ConnectionState.Connected(0, Transport.DIRECT, exit, scope))

        val expected = NotificationText(
            R.string.notification_connected, Detail.Exit("se"), null, StopAction.DISCONNECT, offersNewIdentity = true,
        )
        assertEquals(expected, connected(ExitInfo("192.0.2.1", "se")))
        assertEquals(expected.copy(detail = Detail.Text(R.string.notification_all_apps)), connected(null))
        assertEquals(
            expected.copy(detail = Detail.Text(R.string.notification_some_apps)),
            connected(ExitInfo("192.0.2.1", null), AppScope.Only(2)),
        )
        assertEquals(
            expected.copy(detail = Detail.Text(R.string.notification_most_apps)),
            connected(null, AppScope.Except(2)),
        )
    }

    @Test
    fun `proxy only says that the proxy is ready instead of promising captured apps`() {
        val state = ConnectionState.Connected(0, Transport.DIRECT, null, AppScope.All, mode = ConnectionMode.PROXY)
        assertEquals(
            NotificationText(
                R.string.notification_connected, Detail.Text(R.string.notification_proxy_ready), null,
                StopAction.DISCONNECT, offersNewIdentity = true,
            ),
            notificationText(state),
        )
        assertEquals(
            Detail.Exit("se"),
            notificationText(state.copy(exit = ExitInfo("192.0.2.1", "se")))?.detail,
        )
    }

    @Test
    fun `proxy only reconnecting does not claim that apps are blocked`() {
        val state = ConnectionState.Reconnecting(Transport.OBFS4, null, ConnectionMode.PROXY)
        assertEquals(Detail.Text(R.string.notification_proxy_reconnecting), notificationText(state)?.detail)
    }

    @Test
    fun `a taken proxy port names the port in the notification`() {
        val state = ConnectionState.Failed(
            FailReason.PROXY_PORT_TAKEN, 0, null, 0, holdsTraffic = false, proxyPort = 9050,
        )
        assertEquals(Detail.Port(9050), notificationText(state)?.detail)
        assertEquals(true, notificationText(state)?.offersTryAgain)
    }

    @Test
    fun `while names are blocked nothing says that all is well`() {
        val exit = ExitInfo("192.0.2.1", "se")
        val blocked = ConnectionState.Connected(0, Transport.DIRECT, exit, AppScope.All, namesBlocked = true)
        assertEquals(
            NotificationText(
                R.string.home_private_dns, Detail.Text(R.string.home_private_dns_hint), null, StopAction.DISCONNECT,
                offersNewIdentity = true,
            ),
            notificationText(blocked),
        )
        assertEquals(
            NotificationText(R.string.look_notes, Detail.Text(R.string.hidden_problem), null, StopAction.STOP),
            hiddenNotificationText(blocked, R.string.look_notes),
        )
    }

    @Test
    fun `waiting for internet can be cancelled, or disconnected if it blocks the internet`() {
        assertEquals(StopAction.CANCEL, notificationText(ConnectionState.NoInternet(false))?.stopAction)
        val blocked = notificationText(ConnectionState.NoInternet(true))
        assertEquals(StopAction.DISCONNECT, blocked?.stopAction)
        assertEquals(Detail.Text(R.string.notification_waits_blocked), blocked?.detail)
    }

    @Test
    fun `while hidden no state says what the app does, and stopping still works`() {
        fun hidden(state: ConnectionState) = hiddenNotificationText(state, R.string.look_notes)
        fun failed(reason: FailReason, holds: Boolean) = ConnectionState.Failed(reason, 0, null, 0, holds)

        assertNull(hidden(ConnectionState.Off))
        val running = NotificationText(
            R.string.look_notes, Detail.Text(R.string.hidden_running), stopAction = StopAction.STOP,
        )
        val connected = ConnectionState.Connected(0, Transport.DIRECT, ExitInfo("192.0.2.1", "se"), AppScope.All)
        assertEquals(running, hidden(connected))
        val busy = running.copy(detail = Detail.Text(R.string.hidden_busy))
        assertEquals(busy, hidden(ConnectionState.Preparing(false)))
        assertEquals(busy, hidden(ConnectionState.Reconnecting(Transport.OBFS4, null)))
        assertEquals(
            busy.copy(percent = 46),
            hidden(ConnectionState.Connecting(Transport.SNOWFLAKE, 2, 4, Bootstrap(46, "conn"), null, false)),
        )
        assertEquals(
            running.copy(detail = Detail.Text(R.string.hidden_problem), offersTryAgain = true),
            hidden(failed(FailReason.NOTHING_GOT_THROUGH, holds = true)),
        )
        assertEquals(
            NotificationText(R.string.look_notes, Detail.Text(R.string.hidden_stopped)),
            hidden(failed(FailReason.VPN_TURNED_OFF, holds = false)),
        )
    }

    @Test
    fun `only a failure outlives the service`() {
        fun failed(holds: Boolean) = ConnectionState.Failed(FailReason.NOTHING_GOT_THROUGH, 0, null, 0, holds)

        assertEquals(failed(false), stateWithoutService(failed(false)))
        for (state in listOf(ConnectionState.Disconnecting, ConnectionState.NoInternet(false), failed(true))) {
            assertEquals(ConnectionState.Off, stateWithoutService(state))
        }
    }

    @Test
    fun `a failure offers Disconnect only while it blocks the internet`() {
        fun failed(reason: FailReason, holds: Boolean) =
            notificationText(ConnectionState.Failed(reason, 0, null, 0, holds))

        assertEquals(null, failed(FailReason.NOTHING_GOT_THROUGH, false)?.stopAction)
        assertEquals(StopAction.DISCONNECT, failed(FailReason.NOTHING_GOT_THROUGH, true)?.stopAction)
        assertEquals(
            NotificationText(R.string.notification_disconnected, Detail.Text(R.string.notification_turned_off)),
            failed(FailReason.VPN_TURNED_OFF, false),
        )
    }

    @Test
    fun `a failure offers to try again unless that needs the app or cannot help`() {
        fun offered(reason: FailReason, holds: Boolean) =
            notificationText(ConnectionState.Failed(reason, 0, null, 0, holds))?.offersTryAgain

        val never = setOf(
            FailReason.PERMISSION_DECLINED, FailReason.OTHER_VPN_ALWAYS_ON, FailReason.VPN_TURNED_OFF,
            FailReason.WRONG_APP_FILE,
        )
        for (reason in FailReason.entries) {
            assertEquals("$reason", reason !in never, offered(reason, holds = false))
            assertEquals("$reason", reason !in never, offered(reason, holds = true))
        }
    }
}
