package io.github.center2055.onionhop.ui.bridge

import io.github.center2055.onionhop.AppScope
import io.github.center2055.onionhop.ConnectionState
import io.github.center2055.onionhop.connect.ConnectChoices
import io.github.center2055.onionhop.core.Transport
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class ReconnectOfferTest {
    private val direct = ConnectChoices(Transport.DIRECT)
    private val snowflake = ConnectChoices(Transport.SNOWFLAKE)
    private val connected = ConnectionState.Connected(0, Transport.DIRECT, exit = null, AppScope.All)

    @Test
    fun `offered as long as the connection uses another choice`() {
        assertTrue(connected.needsReconnect(inUse = direct, wants = snowflake))
        assertTrue(ConnectionState.Reconnecting(Transport.DIRECT, null).needsReconnect(direct, snowflake))
        assertFalse("back to the old choice", connected.needsReconnect(direct, direct))
    }

    @Test
    fun `not offered where the next attempt uses the new choice anyway`() {
        val states = listOf(
            ConnectionState.Off, ConnectionState.Preparing(holdsTraffic = true), ConnectionState.NoInternet(holdsTraffic = true),
        )
        for (state in states) assertFalse("$state", state.needsReconnect(inUse = direct, wants = snowflake))
    }
}
