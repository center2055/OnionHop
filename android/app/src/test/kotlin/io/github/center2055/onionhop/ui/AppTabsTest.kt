package io.github.center2055.onionhop.ui

import io.github.center2055.onionhop.AppScope
import io.github.center2055.onionhop.ConnectionState
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.settings.ConnectionMode
import io.github.center2055.onionhop.settings.Settings
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class AppTabsTest {
    @Test
    fun `without a connection the chosen mode decides about the Apps tab`() {
        assertTrue(appsTabAvailable(ConnectionState.Off, Settings(mode = ConnectionMode.VPN)))
        assertTrue(appsTabAvailable(ConnectionState.Off, Settings(mode = ConnectionMode.VPN_AND_PROXY)))
        assertFalse(appsTabAvailable(ConnectionState.Off, Settings(mode = ConnectionMode.PROXY)))
    }

    @Test
    fun `a live connection decides, not a setting that waits for the next reconnect`() {
        val proxy = ConnectionState.Connected(
            1_000, Transport.SNOWFLAKE, null, AppScope.All, mode = ConnectionMode.PROXY,
        )
        val vpn = ConnectionState.Connected(
            1_000, Transport.SNOWFLAKE, null, AppScope.All, mode = ConnectionMode.VPN_AND_PROXY,
        )
        assertFalse(appsTabAvailable(proxy, Settings(mode = ConnectionMode.VPN)))
        assertTrue(appsTabAvailable(vpn, Settings(mode = ConnectionMode.PROXY)))
    }

    @Test
    fun `reconnecting follows the mode of the interrupted connection`() {
        val state = ConnectionState.Reconnecting(Transport.DIRECT, null, mode = ConnectionMode.PROXY)
        assertFalse(appsTabAvailable(state, Settings(mode = ConnectionMode.VPN)))
    }
}
