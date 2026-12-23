package io.github.center2055.onionhop.ui.bridge

import io.github.center2055.onionhop.AppScope
import io.github.center2055.onionhop.ConnectionState
import io.github.center2055.onionhop.FailReason
import io.github.center2055.onionhop.core.Bootstrap
import io.github.center2055.onionhop.core.Transport
import org.junit.Assert.assertEquals
import org.junit.Test

class BridgeSwitchTest {
    private val connecting = ConnectionState.Connecting(
        Transport.OBFS4, attempt = 1, attempts = 1, Bootstrap(2, "conn_pt"), lastFailure = null, holdsTraffic = false,
    )

    @Test
    fun `a bridge that hangs is left at once`() {
        val preparing = ConnectionState.Preparing(holdsTraffic = false)
        for (state in listOf(preparing, connecting, ConnectionState.Reconnecting(Transport.OBFS4, null))) {
            assertEquals(BridgeSwitch.RECONNECT, bridgeSwitch(state))
        }
    }

    @Test
    fun `another bridge is tried at once when the last one did not get through`() {
        fun after(reason: FailReason) = bridgeSwitch(ConnectionState.Failed(reason, 2, Transport.OBFS4, 1, holdsTraffic = false))
        assertEquals(BridgeSwitch.CONNECT, after(FailReason.NOTHING_GOT_THROUGH))
        assertEquals("the user turned it off", BridgeSwitch.LEAVE, after(FailReason.VPN_TURNED_OFF))
    }

    @Test
    fun `a connection that works is not cut by a tap`() {
        assertEquals(BridgeSwitch.LEAVE, bridgeSwitch(ConnectionState.Connected(0, Transport.OBFS4, exit = null, AppScope.All)))
        assertEquals(BridgeSwitch.LEAVE, bridgeSwitch(ConnectionState.Off))
    }
}
