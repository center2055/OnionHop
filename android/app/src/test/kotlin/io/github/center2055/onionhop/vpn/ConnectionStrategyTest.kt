package io.github.center2055.onionhop.vpn

import io.github.center2055.onionhop.ConnectionState
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.net.ExitLookup
import io.github.center2055.onionhop.net.SocksPort
import io.github.center2055.onionhop.settings.ConnectionMode
import kotlinx.coroutines.flow.MutableStateFlow
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class ConnectionStrategyTest {
    private val events = mutableListOf<String>()
    private val ctx = FakeRunContext()
    private val factory = ConnectionStrategyFactory()

    private fun host(alwaysOn: Boolean = false, lockdown: Boolean = false) =
        FakeHost(events).apply { systemVpn = SystemVpn(alwaysOn = alwaysOn, lockdown = lockdown) }

    private fun create(
        requested: ConnectionMode,
        target: ConnectionHost = host(),
        trigger: ConnectTrigger = ConnectTrigger.USER,
        options: VpnOptions = VpnOptions(mode = requested),
    ): ConnectionStrategy = factory.create(requested, target, trigger, ctx, options)

    @Test
    fun `factory creates a separate strategy for each mode`() {
        assertTrue(create(ConnectionMode.VPN) is VpnStrategy)
        assertTrue(create(ConnectionMode.PROXY) is ProxyStrategy)
        assertTrue(create(ConnectionMode.VPN_AND_PROXY) is VpnAndProxyStrategy)
    }

    @Test
    fun `always-on turns proxy into VPN and proxy`() {
        val strategy = create(ConnectionMode.PROXY, host(alwaysOn = true))

        assertTrue(strategy is VpnAndProxyStrategy)
        assertEquals(ConnectionMode.VPN_AND_PROXY, strategy.mode)
        assertTrue(strategy.keepsTrying())
    }

    @Test
    fun `tunnel modes fall back to proxy on a host without a tunnel`() {
        val target = object : ConnectionHost {
            override val ownPackage = "own"
            override val systemVpn = SystemVpn()
            override fun release(startId: Int) = Unit
        }

        assertEquals(ConnectionMode.PROXY, create(ConnectionMode.VPN, target).mode)
        assertTrue(create(ConnectionMode.VPN_AND_PROXY, target) is ProxyStrategy)
    }

    @Test
    fun `proxy strategy keeps trying and never holds traffic`() {
        val strategy = create(
            ConnectionMode.PROXY,
            options = VpnOptions(mode = ConnectionMode.PROXY, proxySocksPort = 12050, proxyHttpPort = 12080),
        )

        assertTrue(strategy.keepsTrying())
        assertFalse(strategy.holdsTraffic(tunnelOpen = true, blockWhileConnecting = true))
        assertEquals(setOf(12050, 12080), strategy.reservedPorts())
    }

    @Test
    fun `VPN strategy keeps the upstream retry and traffic rules`() {
        val user = create(ConnectionMode.VPN)
        assertFalse(user.keepsTrying())
        assertFalse(user.holdsTraffic(tunnelOpen = false, blockWhileConnecting = false))
        assertTrue(user.holdsTraffic(tunnelOpen = true, blockWhileConnecting = false))
        assertTrue(user.holdsTraffic(tunnelOpen = false, blockWhileConnecting = true))
        assertTrue(user.reservedPorts().isEmpty())

        val system = create(ConnectionMode.VPN, trigger = ConnectTrigger.SYSTEM)
        assertTrue(system.keepsTrying())
        assertTrue(system.holdsTraffic(tunnelOpen = false, blockWhileConnecting = false))

        val alwaysOn = create(ConnectionMode.VPN, host(lockdown = true))
        assertTrue(alwaysOn.keepsTrying())
    }

    @Test
    fun `combined strategy holds traffic and reserves both proxy ports`() {
        val strategy = create(
            ConnectionMode.PROXY,
            host(alwaysOn = true),
            options = VpnOptions(mode = ConnectionMode.PROXY, proxySocksPort = 12050, proxyHttpPort = 12080),
        )

        assertTrue(strategy.holdsTraffic(tunnelOpen = false, blockWhileConnecting = false))
        assertEquals(setOf(12050, 12080), strategy.reservedPorts())
        assertEquals(12050, strategy.proxySocksPort)
        assertEquals(12080, strategy.proxyHttpPort)
    }

    @Test
    fun `only proxy modes add the public listeners to the Tor request`() {
        val options = VpnOptions(
            mode = ConnectionMode.PROXY,
            allowLanProxy = true,
            proxySocksPort = 12050,
            proxyHttpPort = 12080,
        )
        val base = ConnectRequest(SocksPort(), null, null)

        val proxy = create(ConnectionMode.PROXY, options = options)
        val proxyRequest = proxy.request(base)
        assertTrue(proxyRequest.proxyEnabled)
        assertTrue(proxyRequest.proxyAllowLan)
        assertEquals(12050, proxyRequest.proxySocksPort)
        assertEquals(12080, proxyRequest.proxyHttpPort)

        val both = create(ConnectionMode.VPN_AND_PROXY, options = options)
        assertTrue(both.request(base).proxyEnabled)
        assertEquals(12050, both.request(base).proxySocksPort)

        val vpn = create(ConnectionMode.VPN)
        assertEquals(base, vpn.request(base))
    }

    /** A run context that only needs to exist for strategy construction; these tests do not start a connection. */
    private class FakeRunContext : ConnectionRunContext {
        private val events = mutableListOf<String>()
        override val tunnel = TunSession(FakeEngine(events)) { true }
        override val parts = ConnectionParts(
            connector = FakeConnector(),
            tunnel = tunnel,
            networks = FakeNetworks(),
            names = FakeNames(events),
            exits = ExitLookup { _, _ -> null },
            options = MutableStateFlow(VpnOptions()),
            memory = FakeMemory(),
            socksPort = SocksPort(),
            standby = FakeStandby(),
            bootCount = { 1 },
            elapsedRealtime = { 0 },
            log = {},
        )
        override val host: ConnectionHost? = null
        override val trigger = ConnectTrigger.USER
        override var holdsTraffic = false
        override val currentState: ConnectionState = ConnectionState.Off

        override fun log(line: String) = Unit
        override fun updateState(transform: (ConnectionState) -> ConnectionState) = Unit
        override fun showChecking(transport: Transport) = Unit
        override suspend fun closeTunnel() = tunnel.close()
        override suspend fun stopSession() = Unit
    }
}
