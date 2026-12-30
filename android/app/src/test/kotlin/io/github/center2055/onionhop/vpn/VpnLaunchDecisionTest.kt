package io.github.center2055.onionhop.vpn

import io.github.center2055.onionhop.settings.ConnectionMode
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class VpnLaunchDecisionTest {
    @Test
    fun `proxy only never needs the VPN service or its permission`() {
        assertFalse(requiresVpnService(ConnectionMode.PROXY, alwaysOnVpn = false))
    }

    @Test
    fun `both modes with a tunnel need the VPN service`() {
        assertTrue(requiresVpnService(ConnectionMode.VPN, alwaysOnVpn = false))
        assertTrue(requiresVpnService(ConnectionMode.VPN_AND_PROXY, alwaysOnVpn = false))
    }

    @Test
    fun `Android always-on keeps using the VPN service even when Proxy is chosen`() {
        assertTrue(requiresVpnService(ConnectionMode.PROXY, alwaysOnVpn = true))
    }

    @Test
    fun `the always-on setting names this app`() {
        assertEquals(true, alwaysOnVpnFrom({ "com.example" }, "com.example"))
    }

    @Test
    fun `an unset or foreign always-on VPN is no`() {
        assertEquals(false, alwaysOnVpnFrom({ null }, "com.example"))
        assertEquals(false, alwaysOnVpnFrom({ "com.other" }, "com.example"))
    }

    @Test
    fun `a hidden setting that Android refuses to read is unknown`() {
        assertNull(alwaysOnVpnFrom({ throw SecurityException("not readable") }, "com.example"))
    }
}
