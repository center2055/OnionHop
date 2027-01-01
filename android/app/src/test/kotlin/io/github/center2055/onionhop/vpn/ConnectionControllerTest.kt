package io.github.center2055.onionhop.vpn

import io.github.center2055.onionhop.AppScope
import io.github.center2055.onionhop.ConnectionState
import io.github.center2055.onionhop.ConnectionState.Connected
import io.github.center2055.onionhop.ConnectionState.Connecting
import io.github.center2055.onionhop.ConnectionState.Failed
import io.github.center2055.onionhop.ConnectionState.NoInternet
import io.github.center2055.onionhop.ConnectionState.Off
import io.github.center2055.onionhop.ConnectionState.Preparing
import io.github.center2055.onionhop.ConnectionState.Reconnecting
import io.github.center2055.onionhop.ExitInfo
import io.github.center2055.onionhop.FailReason
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.engine.RouteHop
import io.github.center2055.onionhop.engine.TorStartException
import io.github.center2055.onionhop.net.ExitLookup
import io.github.center2055.onionhop.net.LOOPBACK
import io.github.center2055.onionhop.net.NetworkStatus.Offline
import io.github.center2055.onionhop.net.NetworkStatus.Online
import io.github.center2055.onionhop.net.SocksPort
import io.github.center2055.onionhop.settings.ConnectionMode
import io.github.center2055.onionhop.vpn.FakeConnector.Companion.attempting
import io.github.center2055.onionhop.vpn.FakeConnector.Companion.fails
import io.github.center2055.onionhop.vpn.FakeConnector.Companion.hangs
import io.github.center2055.onionhop.vpn.FakeConnector.Companion.hangsAndStopsAfter
import io.github.center2055.onionhop.vpn.FakeConnector.Companion.succeeds
import io.github.center2055.onionhop.vpn.FakeEngine.Companion.NAMES_OFF
import io.github.center2055.onionhop.vpn.FakeEngine.Companion.NAMES_ON
import io.github.center2055.onionhop.vpn.FakeNames.Companion.RECHECK
import java.io.IOException
import java.net.ServerSocket
import kotlin.time.Duration.Companion.seconds
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.currentTime
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test

class ConnectionControllerTest {
    /** What happens to the tunnel and to names, in order. */
    private val steps = mutableListOf<String>()

    /** The tunnel alone. */
    private val events get() = steps.filter { it !in setOf(NAMES_ON, NAMES_OFF, RECHECK) }
    private val connector = FakeConnector()
    private val engine = FakeEngine(steps)
    private val host = FakeHost(steps)
    private val networks = FakeNetworks()
    private val names = FakeNames(steps)
    private val options = MutableStateFlow(VpnOptions())
    private val memory = FakeMemory()
    private val standby = FakeStandby()
    private val socksPort = SocksPort().apply { guard() }
    private val port = socksPort.number.value
    private var boot = 1
    private var exitIp: String? = "192.0.2.7"
    private val exits = ExitLookup { _, whileOpen -> exitIp?.also { whileOpen(FakeSession.EXIT_SERVER) } }
    private val nothingThere = ConnectOutcome.Failed(FailReason.NOTHING_GOT_THROUGH, 10, Transport.OBFS4, attempts = 3)

    private val history = mutableListOf<ConnectionState>()

    @After
    fun freePort() = socksPort.release()

    private fun anOpenPort(): Int = ServerSocket(0, 1, LOOPBACK).use { it.localPort }

    /** [body] talks to a controller whose service answers every connect, as Android does. */
    private fun test(body: suspend TestScope.(ConnectionController) -> Unit) = runTest {
        val tunnel = TunSession(engine) { true }
        val parts = ConnectionParts(
            connector, tunnel, networks, names, exits, options, memory, socksPort, standby, { boot },
            { currentTime }, log = {},
        )
        val controller = ConnectionController(parts, backgroundScope)
        backgroundScope.launch { controller.state.collect { history += it } }
        runCurrent()
        body(controller)
    }

    private fun TestScope.connect(controller: ConnectionController, trigger: ConnectTrigger = ConnectTrigger.USER) {
        controller.connect(trigger)
        controller.serviceStarted(host, START_ID)
        runCurrent()
    }

    private fun TestScope.connected(controller: ConnectionController, session: FakeSession = FakeSession()): FakeSession {
        connector.attempts += succeeds(session)
        connect(controller)
        wait(1_000)
        assertTrue(controller.state.value is Connected)
        return session
    }

    private fun TestScope.wait(millis: Long) {
        advanceTimeBy(millis)
        runCurrent()
    }

    private val tunnelIsOpen: Boolean
        get() = events.count { it.startsWith("establish") } > events.count { it.startsWith("close") }

    private inline fun <reified T : ConnectionState> ConnectionController.stateAs(): T = state.value as T

    // How much the apps move

    @Test
    fun `traffic counts from connecting to disconnecting, also through a reconnect`() = test { controller ->
        connected(controller)
        engine.traffic = Traffic(10, 100)
        assertEquals(TrafficReading(Traffic(10, 100), currentTime), controller.traffic())
        connector.attempts += succeeds(FakeSession())
        controller.reconnect()
        wait(1_000)
        assertTrue(controller.state.value is Connected)
        engine.traffic = Traffic(15, 150)
        assertEquals(Traffic(15, 150), controller.traffic().total)
        controller.disconnect()
        wait(1_000)
        assertEquals(Traffic.None, controller.traffic().total)
    }

    // The way up

    @Test
    fun `goes through every state on the way up and opens the tunnel last`() = test { controller ->
        val session = FakeSession()
        connector.attempts += { request, report ->
            delay(500)
            report(attempting(30))
            delay(500)
            report(ConnectProgress.Checking(Transport.OBFS4))
            delay(500)
            assertFalse(tunnelIsOpen)
            session.socksPort = request.socksPort.number.value
            ConnectOutcome.Ready(session)
        }
        connect(controller)
        wait(1_500)

        assertEquals(
            listOf(Off, Preparing(false)),
            history.take(2),
        )
        assertEquals(30, (history[2] as Connecting).bootstrap.percent)
        assertEquals(ConnectionState.Checking(Transport.OBFS4, holdsTraffic = false), history[3])
        assertEquals(Connected(1_500, Transport.OBFS4, ExitInfo("192.0.2.7", "se"), AppScope.All), history.last())
        assertEquals(listOf("establish 1", "start 1 on $port"), events)
        assertTrue(controller.wanted)
    }

    @Test
    fun `a missing permission is asked for before anything starts`() = test { controller ->
        controller.permissionNeeded()
        runCurrent()
        assertEquals(ConnectionState.NeedsPermission, controller.state.value)

        controller.permissionRefused(FailReason.PERMISSION_DECLINED)
        runCurrent()
        assertEquals(FailReason.PERMISSION_DECLINED, controller.stateAs<Failed>().reason)

        controller.permissionNeeded()
        connected(controller)
    }

    @Test
    fun `connecting twice starts one attempt`() = test { controller ->
        connect(controller)
        connect(controller)
        connect(controller, ConnectTrigger.SYSTEM)
        wait(1_000)
        assertEquals(1, connector.requests.size)

        controller.disconnect()
        connected(controller)
        connect(controller)
        wait(1_000)
        assertEquals(2, connector.requests.size)
        assertEquals(1, events.count { it.startsWith("establish") })
    }

    @Test
    fun `without a service the connection gives up`() = test { controller ->
        controller.connect(ConnectTrigger.USER)
        wait(10_000)
        assertEquals(FailReason.INTERNAL, controller.stateAs<Failed>().reason)
        assertTrue(connector.requests.isEmpty())
    }

    @Test
    fun `an unexpected exception ends the attempt and not the app`() = test { controller ->
        connector.attempts += { _, _ -> error("broken") }
        connect(controller)
        wait(1)
        assertEquals(FailReason.INTERNAL, controller.stateAs<Failed>().reason)
    }

    // Failing

    @Test
    fun `a failed first connect leaves the normal connection alone`() = test { controller ->
        connector.attempts += fails(nothingThere)
        connect(controller)
        wait(1_000)

        assertEquals(Failed(FailReason.NOTHING_GOT_THROUGH, 10, Transport.OBFS4, 3, false), controller.state.value)
        assertTrue(events.isEmpty())
        assertEquals(listOf(START_ID), host.released)
        assertFalse(controller.wanted)
        wait(600_000)
        assertEquals(1, connector.requests.size)

        connected(controller)
    }

    @Test
    fun `with blocking on, the tunnel opens first and stays after a failure`() = test { controller ->
        options.value = VpnOptions(blockWhileConnecting = true)
        connector.attempts += fails(nothingThere)
        connect(controller)
        assertTrue(tunnelIsOpen)
        assertTrue(controller.stateAs<Connecting>().holdsTraffic)
        wait(1_000)

        assertTrue(controller.stateAs<Failed>().holdsTraffic)
        assertTrue(tunnelIsOpen)
        assertTrue(host.released.isEmpty())
        wait(600_000)
        assertEquals(1, connector.requests.size)

        controller.disconnect()
        runCurrent()
        assertEquals(Off, controller.state.value)
        assertFalse(tunnelIsOpen)
        assertEquals(listOf(START_ID), host.released)
    }

    @Test
    fun `blocking that is turned on during a connect starts at once`() = test { controller ->
        connect(controller)
        assertFalse(controller.stateAs<Connecting>().holdsTraffic)
        options.value = VpnOptions(blockWhileConnecting = true)
        wait(1_000)
        assertTrue(tunnelIsOpen)
        assertTrue(controller.stateAs<Connecting>().holdsTraffic)
        assertEquals("the attempt goes on", 1, connector.requests.size)
    }

    @Test
    fun `blocking that is turned on while offline starts at once and outlasts a failure`() = test { controller ->
        networks.status.value = Offline
        connect(controller)
        wait(1_000)
        assertEquals(NoInternet(holdsTraffic = false), controller.state.value)
        options.value = VpnOptions(blockWhileConnecting = true)
        wait(1_000)
        assertTrue(tunnelIsOpen)
        assertEquals(NoInternet(holdsTraffic = true), controller.state.value)

        connector.attempts += fails(nothingThere)
        networks.status.value = Online(2)
        wait(1_000)
        assertTrue(controller.stateAs<Failed>().holdsTraffic)
        assertTrue(tunnelIsOpen)
    }

    @Test
    fun `a new app list counts even after a failure that blocks the internet`() = test { controller ->
        options.value = VpnOptions(AppRule.Except(setOf("browser")), blockWhileConnecting = true)
        connector.attempts += fails(nothingThere)
        connect(controller)
        wait(1_000)
        assertTrue(controller.stateAs<Failed>().holdsTraffic)
        assertEquals(1, host.specs.size)

        options.value = VpnOptions(AppRule.All, blockWhileConnecting = true)
        wait(1_000)
        assertEquals(2, host.specs.size)
        assertNotEquals(host.specs.first(), host.specs.last())
        assertEquals("the new tunnel is there before the old one goes", "establish 2", events[2])
        assertTrue(controller.stateAs<Failed>().holdsTraffic)

        controller.disconnect()
        runCurrent()
        options.value = VpnOptions(AppRule.Except(setOf("browser")))
        wait(5_000)
        assertFalse("nothing may open it again", tunnelIsOpen)
        assertEquals(2, host.specs.size)
    }

    @Test
    fun `trying again after a failure that blocks the internet lets nothing out`() = test { controller ->
        options.value = VpnOptions(blockWhileConnecting = true)
        connector.attempts += fails(nothingThere)
        connect(controller)
        wait(1_000)
        assertTrue(controller.stateAs<Failed>().holdsTraffic)

        connect(controller)
        assertTrue(controller.stateAs<Connecting>().holdsTraffic)
        assertTrue(tunnelIsOpen)
        assertFalse("close 1" in events)
        assertEquals(2, connector.requests.size)
    }

    @Test
    fun `an always-on VPN blocks from the start and never stops trying`() = test { controller ->
        host.systemVpn = SystemVpn(alwaysOn = true, lockdown = true)
        repeat(7) { connector.attempts += fails(nothingThere, afterMillis = 0) }
        connect(controller, ConnectTrigger.SYSTEM)
        assertTrue(tunnelIsOpen)
        assertTrue(controller.stateAs<Failed>().holdsTraffic)
        assertEquals(host.systemVpn, controller.systemVpn.value)

        for ((index, pause) in listOf(15, 30, 60, 120, 300, 300).withIndex()) {
            wait(pause * 1_000L - 1)
            assertEquals(index + 1, connector.requests.size)
            wait(1)
            assertEquals(index + 2, connector.requests.size)
        }
        assertTrue(tunnelIsOpen)
    }

    @Test
    fun `connect during a pause tries again at once`() = test { controller ->
        connector.attempts += fails(nothingThere)
        connect(controller, ConnectTrigger.SYSTEM)
        wait(2_000)
        assertEquals(1, connector.requests.size)
        connect(controller)
        assertEquals(2, connector.requests.size)
    }

    @Test
    fun `a tunnel that does not work is not called connected`() = test { controller ->
        engine.works = false
        val session = FakeSession()
        connector.attempts += succeeds(session)
        connect(controller)
        wait(1_000)
        assertEquals(FailReason.INTERNAL, controller.stateAs<Failed>().reason)
        assertTrue(session.stopped)
        assertFalse(tunnelIsOpen)
        assertTrue(history.none { it is Connected })
    }

    @Test
    fun `a permission lost meanwhile is final even for an always-on VPN`() = test { controller ->
        host.refusal = Established.NoPermission
        connect(controller, ConnectTrigger.SYSTEM)
        assertEquals(FailReason.PERMISSION_DECLINED, controller.stateAs<Failed>().reason)
        assertEquals(listOf(START_ID), host.released)
    }

    // Staying connected

    @Test
    fun `when Tor dies the tunnel stays and the same way is tried first`() = test { controller ->
        val first = connected(controller, FakeSession(Transport.SNOWFLAKE))
        connector.attempts += hangs(attempting(40, Transport.SNOWFLAKE))
        first.die()
        runCurrent()

        assertEquals(40, controller.stateAs<Reconnecting>().bootstrap?.percent)
        assertTrue(first.stopped)
        assertTrue(tunnelIsOpen)
        assertEquals(ConnectRequest(socksPort, Transport.SNOWFLAKE, null), connector.requests.last())
    }

    @Test
    fun `reconnecting pauses after failures and then succeeds on the same tunnel`() = test { controller ->
        val first = connected(controller)
        connector.attempts += fails(nothingThere)
        connector.attempts += succeeds(FakeSession(Transport.WEBTUNNEL))
        first.die()
        wait(1_000)
        assertEquals(Reconnecting(Transport.OBFS4, null), controller.state.value)
        wait(15_000)
        assertEquals(null, connector.requests.last().tryFirst)
        wait(1_000)

        assertEquals(Transport.WEBTUNNEL, controller.stateAs<Connected>().transport)
        assertEquals(listOf("establish 1", "start 1 on $port"), events)
        assertTrue(history.none { it is Failed })
    }

    @Test
    fun `a Tor that keeps dying is not restarted without a pause`() = test { controller ->
        val first = connected(controller)
        val second = FakeSession()
        connector.attempts += succeeds(second)
        first.die()
        wait(1_000)
        assertTrue(controller.state.value is Connected)
        second.die()
        runCurrent()
        assertEquals(2, connector.requests.size)
        wait(15_000)
        assertEquals(3, connector.requests.size)
    }

    @Test
    fun `an engine that stops is noticed and replaced`() = test { controller ->
        connected(controller)
        connector.attempts += succeeds(FakeSession())
        engine.isRunning = false
        wait(5_000)
        assertTrue(controller.state.value is Reconnecting)
        wait(1_000)
        assertTrue(controller.state.value is Connected)
        assertEquals("establish 2", events[2])
        assertEquals("start 2 on $port", events.last())
    }

    @Test
    fun `a new SOCKS port moves the open tunnel without a gap`() = test { controller ->
        val first = connected(controller)
        connector.attempts += { request, report ->
            request.socksPort.release()
            ServerSocket(port, 1, LOOPBACK).use { request.socksPort.guard() }
            succeeds(FakeSession())(request, report)
        }
        first.die()
        runCurrent()
        val newPort = socksPort.number.value
        assertNotEquals(port, newPort)
        assertTrue(controller.state.value is Reconnecting)
        val moved = listOf("establish 2", "stop", "close 1", "start 2 on $newPort")
        assertEquals("the tunnel must not wait for Tor", moved, events.drop(2))
        wait(1_000)
        assertTrue(controller.state.value is Connected)
        assertEquals(moved, events.drop(2))
    }

    @Test
    fun `while Tor is down no other app can take its port`() = test { controller ->
        val first = connected(controller)
        connector.attempts += fails(nothingThere)
        first.die()
        wait(1_000)
        assertTrue(controller.state.value is Reconnecting)
        assertThrows(IOException::class.java) { ServerSocket(port, 1, LOOPBACK) }

        controller.disconnect()
        runCurrent()
        ServerSocket(port, 1, LOOPBACK).close()
    }

    @Test
    fun `a public proxy port that another listener holds is named and ends the attempt`() = test { controller ->
        ServerSocket(0, 1, LOOPBACK).use { busy ->
            val free = ServerSocket(0, 1, LOOPBACK).use { it.localPort }
            options.value = VpnOptions(
                mode = ConnectionMode.PROXY,
                proxySocksPort = busy.localPort,
                proxyHttpPort = free,
            )
            connector.attempts += succeeds(FakeSession())
            connect(controller)
            wait(1_000)
            val failed = controller.stateAs<Failed>()
            assertEquals(FailReason.PROXY_PORT_TAKEN, failed.reason)
            assertEquals(busy.localPort, failed.proxyPort)
            assertTrue("Tor must not start while its public port is held", connector.requests.isEmpty())
        }
    }

    @Test
    fun `Tor that cannot bind a public proxy port reports that port`() = test { controller ->
        val held = ServerSocket(0, 1, LOOPBACK)
        val socks = held.localPort
        val http = ServerSocket(0, 1, LOOPBACK).use { it.localPort }
        held.close()
        options.value = VpnOptions(
            mode = ConnectionMode.PROXY,
            proxySocksPort = socks,
            proxyHttpPort = http,
        )
        connector.attempts += { _, _ -> throw TorStartException.PortInUse(socks, emptyList()) }
        connect(controller)
        wait(1_000)
        val failed = controller.stateAs<Failed>()
        assertEquals(FailReason.PROXY_PORT_TAKEN, failed.reason)
        assertEquals(socks, failed.proxyPort)
        assertEquals(1, connector.requests.size)
    }

    @Test
    fun `proxy mode connects without a tunnel and opens only the public listeners`() = test { controller ->
        val socks = anOpenPort()
        val http = anOpenPort()
        names.hasFixedServer.value = true
        options.value = VpnOptions(
            mode = ConnectionMode.PROXY,
            proxySocksPort = socks,
            proxyHttpPort = http,
            blockWhileConnecting = true,
        )
        connected(controller)

        val state = controller.stateAs<Connected>()
        assertEquals(ConnectionMode.PROXY, state.mode)
        assertEquals(socks, state.proxySocksPort)
        assertEquals(http, state.proxyHttpPort)
        assertFalse(state.proxyLan)
        assertFalse(tunnelIsOpen)
        assertTrue(host.specs.isEmpty())
        assertFalse("names on" in steps || "names off" in steps)
        val request = connector.requests.single()
        assertTrue(request.proxyEnabled)
        assertEquals(socks, request.proxySocksPort)
        assertEquals(http, request.proxyHttpPort)
    }

    @Test
    fun `VPN and proxy mode opens the tunnel and the public listeners`() = test { controller ->
        val socks = anOpenPort()
        val http = anOpenPort()
        options.value = VpnOptions(
            mode = ConnectionMode.VPN_AND_PROXY,
            proxySocksPort = socks,
            proxyHttpPort = http,
        )
        connected(controller)

        val state = controller.stateAs<Connected>()
        assertEquals(ConnectionMode.VPN_AND_PROXY, state.mode)
        assertEquals(socks, state.proxySocksPort)
        assertEquals(http, state.proxyHttpPort)
        assertTrue(tunnelIsOpen)
        assertTrue("names on" in steps)
        val request = connector.requests.single()
        assertTrue(request.proxyEnabled)
        assertEquals(socks, request.proxySocksPort)
        assertEquals(http, request.proxyHttpPort)
    }

    @Test
    fun `proxy chosen under always-on VPN becomes VPN and proxy`() = test { controller ->
        val socks = anOpenPort()
        val http = anOpenPort()
        host.systemVpn = SystemVpn(alwaysOn = true)
        options.value = VpnOptions(
            mode = ConnectionMode.PROXY,
            proxySocksPort = socks,
            proxyHttpPort = http,
        )
        connected(controller)

        val state = controller.stateAs<Connected>()
        assertEquals(ConnectionMode.VPN_AND_PROXY, state.mode)
        assertTrue(tunnelIsOpen)
        assertTrue(connector.requests.single().proxyEnabled)
    }

    @Test
    fun `proxy mode keeps trying after a failed user-started attempt`() = test { controller ->
        options.value = VpnOptions(mode = ConnectionMode.PROXY, proxySocksPort = anOpenPort(), proxyHttpPort = anOpenPort())
        connector.attempts += fails(nothingThere, afterMillis = 0)
        connector.attempts += fails(nothingThere, afterMillis = 0)
        connect(controller)
        wait(1_000)
        assertEquals(1, connector.requests.size)
        assertFalse(tunnelIsOpen)

        wait(15_000)
        assertEquals(2, connector.requests.size)
        assertFalse(tunnelIsOpen)
    }

    @Test
    fun `a chosen app that is installed again gets into the tunnel`() = test { controller ->
        options.value = VpnOptions(apps = AppRule.Only(setOf("chat")), uids = setOf(10_100))
        connected(controller)
        options.value = options.value.copy(uids = setOf(10_200))
        wait(1_000)
        assertEquals(setOf(10_200), host.specs.last().uids)
        assertEquals(listOf("establish 2", "stop", "close 1", "start 2 on $port"), events.drop(2))
    }

    @Test
    fun `an error while changing the tunnel blocks the internet and not the app`() = test { controller ->
        connected(controller)
        engine.breaksWith = IOException("no space left")
        options.value = VpnOptions(allowLan = true)
        wait(6_000)
        assertTrue(controller.state.value is Reconnecting)
        assertTrue(tunnelIsOpen)

        engine.breaksWith = null
        connector.attempts += succeeds(FakeSession())
        wait(16_000)
        assertTrue(controller.state.value is Connected)
    }

    @Test
    fun `new app list changes the tunnel once and keeps the connection`() = test { controller ->
        val session = connected(controller)
        options.value = VpnOptions(apps = AppRule.Only(setOf("a")))
        wait(500)
        options.value = VpnOptions(apps = AppRule.Only(setOf("a", "b")))
        wait(1_000)
        assertEquals(AppScope.Only(2), controller.stateAs<Connected>().scope)
        assertEquals(2, host.specs.size)
        assertEquals(listOf("establish 2", "stop", "close 1", "start 2 on $port"), events.drop(2))
        assertFalse(session.stopped)
    }

    @Test
    fun `new identity and a new exit country use the running Tor and look the exit up again`() = test { controller ->
        val session = connected(controller)
        exitIp = "192.0.2.8"
        controller.newIdentity()
        runCurrent()
        assertEquals(1, session.identities)
        assertEquals("192.0.2.8", controller.stateAs<Connected>().exit?.ip)

        exitIp = null
        options.value = VpnOptions(exitCountry = "de")
        runCurrent()
        assertEquals(listOf<String?>("de"), session.exitCountries)
        assertEquals(null, controller.stateAs<Connected>().exit)
        exitIp = "192.0.2.9"
        wait(10_000)
        assertEquals("192.0.2.9", controller.stateAs<Connected>().exit?.ip)
        assertEquals(1, connector.requests.size)
    }

    @Test
    fun `the route is known only while connected`() = test { controller ->
        assertEquals(emptyList<RouteHop>(), controller.route())
        val session = connected(controller)
        assertEquals(session.routeToExit, controller.route())
        session.die()
        runCurrent()
        assertEquals(emptyList<RouteHop>(), controller.route())
    }

    @Test
    fun `the route belongs to the exit that is shown`() = test { controller ->
        exitIp = null
        val session = connected(controller)
        assertEquals("no exit yet, so the newest route", session.route, controller.route())
        exitIp = "192.0.2.7"
        wait(10_000)
        val route = session.routeToExit
        session.route = listOf(RouteHop("guard", "de"), RouteHop("middle", "fr"), RouteHop("exit", "at"))
        assertEquals("a newer circuit does not matter", route, controller.route())

        session.routeToExit = emptyList()
        controller.newIdentity()
        runCurrent()
        assertEquals("unknown is better than wrong", emptyList<RouteHop>(), controller.route())
        session.route = listOf(RouteHop("guard", "de"), RouteHop("middle", "fr"), RouteHop("exit", "se"))
        assertEquals("a route to the same country can be shown", session.route, controller.route())
    }

    @Test
    fun `an old route is not shown for a new exit country`() = test { controller ->
        val session = connected(controller)
        exitIp = null
        options.value = VpnOptions(exitCountry = "nl")
        runCurrent()
        assertEquals(emptyList<RouteHop>(), controller.route())
        session.route = listOf(RouteHop("guard", "de"), RouteHop("middle", "fr"), RouteHop("exit", "nl"))
        assertEquals(session.route, controller.route())
    }

    @Test
    fun `the exit is looked up again only when a delayed new identity is there`() = test { controller ->
        val session = connected(controller)
        session.identityDelay = 8.seconds
        controller.newIdentity()
        wait(8_000)
        assertEquals(null, controller.stateAs<Connected>().exit)
        exitIp = "192.0.2.8"
        wait(1_000)
        assertEquals("192.0.2.8", controller.stateAs<Connected>().exit?.ip)
    }

    // Names, and a fixed Private DNS server

    @Test
    fun `names are on before a new tunnel opens`() = test { controller ->
        connected(controller)
        assertEquals(listOf(NAMES_OFF, NAMES_ON, "establish 1", "start 1 on $port"), steps)
    }

    @Test
    fun `an open tunnel gives no answers until Tor is ready`() = test { controller ->
        names.hasFixedServer.value = true
        names.work = true
        options.value = VpnOptions(blockWhileConnecting = true)
        connector.attempts += fails(nothingThere)
        connect(controller, ConnectTrigger.SYSTEM)
        wait(1_000)
        val opened = listOf(NAMES_OFF, "establish 1", "start 1 on $port")
        assertEquals(opened, steps)

        connector.attempts += succeeds(FakeSession())
        wait(16_000)
        assertTrue(controller.state.value is Connected)
        assertEquals(opened + listOf(NAMES_ON, RECHECK), steps)
    }

    @Test
    fun `names go off before Tor stops, and Android checks again after a reconnect`() = test { controller ->
        names.hasFixedServer.value = true
        names.work = true
        val first = connected(controller, FakeSession(stopMillis = 2_000))
        steps.clear()
        connector.attempts += succeeds(FakeSession())
        first.die()
        runCurrent()
        assertFalse(first.stopped)
        assertEquals(listOf(NAMES_OFF), steps)
        wait(3_000)
        assertTrue(controller.state.value is Connected)
        assertEquals(listOf(NAMES_OFF, NAMES_ON, RECHECK), steps)

        steps.clear()
        controller.disconnect()
        runCurrent()
        assertEquals(1, steps.count { it == NAMES_OFF })
        assertFalse(NAMES_ON in steps)
    }

    @Test
    fun `it says connected as soon as names work`() = test { controller ->
        names.hasFixedServer.value = true
        connector.attempts += succeeds(FakeSession())
        connect(controller)
        wait(4_000)
        assertEquals(ConnectionState.Checking(Transport.OBFS4, holdsTraffic = true), controller.state.value)
        names.work = true
        wait(1_000)
        assertFalse(controller.stateAs<Connected>().namesBlocked)
        assertTrue(history.none { it is Connected && it.namesBlocked })
    }

    @Test
    fun `names that do not work are never called a calm connected`() = test { controller ->
        names.hasFixedServer.value = true
        connector.attempts += succeeds(FakeSession())
        connect(controller)
        wait(10_999)
        assertTrue(controller.state.value is ConnectionState.Checking)
        wait(1)
        assertTrue(controller.stateAs<Connected>().namesBlocked)
        assertTrue(history.none { it is Connected && !it.namesBlocked })

        steps.clear()
        wait(60_000)
        assertEquals("Android is asked every 30 s", listOf(RECHECK, RECHECK), steps)
        names.work = true
        wait(2_000)
        assertFalse(controller.stateAs<Connected>().namesBlocked)

        names.work = false
        wait(9_000)
        assertFalse("Android may still be checking", controller.stateAs<Connected>().namesBlocked)
        wait(4_000)
        assertTrue(controller.stateAs<Connected>().namesBlocked)
        assertEquals("the exit stays", "se", controller.stateAs<Connected>().exit?.countryCode)
        names.hasFixedServer.value = false
        runCurrent()
        assertFalse("the setting is Automatic again", controller.stateAs<Connected>().namesBlocked)
    }

    @Test
    fun `Android is asked to check names now and then while they work`() = test { controller ->
        names.hasFixedServer.value = true
        names.work = true
        connected(controller)
        steps.clear()
        wait(29_000)
        assertTrue(steps.isEmpty())
        wait(1_000)
        assertEquals(listOf(RECHECK), steps)
        wait(299_000)
        assertEquals(listOf(RECHECK), steps)
        wait(1_000)
        assertEquals(listOf(RECHECK, RECHECK), steps)

        steps.clear()
        options.value = VpnOptions(exitCountry = "de")
        wait(29_000)
        assertTrue("Android still uses the old exit", steps.isEmpty())
        wait(1_000)
        assertEquals("the new country may have no exit for the server", listOf(RECHECK), steps)
    }

    @Test
    fun `an error while asking Android about names does not end the connection`() = test { controller ->
        names.hasFixedServer.value = true
        names.breaksWith = SecurityException("not your package")
        val session = FakeSession()
        connector.attempts += succeeds(session)
        connect(controller)
        wait(60_000)
        assertTrue(controller.stateAs<Connected>().namesBlocked)
        options.value = VpnOptions(allowLan = true)
        wait(5_000)
        assertTrue(RECHECK in steps)
        assertTrue(tunnelIsOpen)
        assertFalse(session.stopped)

        names.breaksWith = null
        names.work = true
        wait(2_000)
        assertFalse(controller.stateAs<Connected>().namesBlocked)
    }

    @Test
    fun `setting the server back to automatic ends the wait`() = test { controller ->
        names.hasFixedServer.value = true
        connector.attempts += succeeds(FakeSession())
        connect(controller)
        wait(3_000)
        names.hasFixedServer.value = false
        wait(1_000)
        assertFalse(controller.stateAs<Connected>().namesBlocked)
    }

    @Test
    fun `a Tor that dies while names are awaited was never connected`() = test { controller ->
        names.hasFixedServer.value = true
        val session = FakeSession()
        connector.attempts += succeeds(session)
        connect(controller)
        wait(3_000)
        session.die()
        wait(20_000)
        assertTrue(session.stopped)
        assertTrue(tunnelIsOpen)
        assertEquals(NAMES_OFF, steps.last())
        assertTrue(history.none { it is Connected })
    }

    @Test
    fun `without a fixed server nothing waits and nothing is checked`() = test { controller ->
        connected(controller)
        options.value = VpnOptions(allowLan = true)
        wait(60_000)
        assertFalse(controller.stateAs<Connected>().namesBlocked)
        assertFalse(RECHECK in steps)
    }

    @Test
    fun `Android checks again when the tunnel was replaced, and only then`() = test { controller ->
        names.hasFixedServer.value = true
        names.work = true
        connected(controller)
        steps.clear()
        options.value = VpnOptions(exitCountry = "de") // needs no other tunnel
        wait(5_000)
        assertTrue(steps.isEmpty())
        options.value = VpnOptions(allowLan = true)
        wait(5_000)
        assertEquals(listOf("establish 2", "stop", "close 1", "start 2 on $port", RECHECK), steps)
    }

    // Networks

    @Test
    fun `without internet nothing is tried until it is back`() = test { controller ->
        networks.status.value = Offline
        connect(controller)
        wait(1_000)
        assertEquals(NoInternet(holdsTraffic = false), controller.state.value)
        wait(3_600_000)
        assertTrue(connector.requests.isEmpty())

        networks.status.value = Online(2)
        runCurrent()
        assertTrue(controller.state.value is Connecting)
    }

    @Test
    fun `whoever wants blocking gets it before there is a network`() {
        val waysToBlock = mapOf<String, suspend TestScope.(ConnectionController) -> Unit>(
            "setting" to { controller ->
                options.value = VpnOptions(blockWhileConnecting = true)
                connect(controller)
            },
            "system" to { controller -> connect(controller, ConnectTrigger.SYSTEM) },
        )
        for ((way, start) in waysToBlock) for (status in listOf(Offline, Online(1, captivePortal = true))) {
            steps.clear()
            networks.status.value = status
            options.value = VpnOptions()
            test { controller ->
                start(controller)
                assertTrue("$way, $status", tunnelIsOpen)
                wait(1_000)
                assertEquals("$way, $status", NoInternet(holdsTraffic = true), controller.state.value)
                assertTrue(connector.requests.isEmpty())
                controller.disconnect()
                runCurrent()
            }
        }
    }

    @Test
    fun `a tunnel that fails while offline is tried again if nobody is watching`() = test { controller ->
        networks.status.value = Offline
        engine.works = false
        connect(controller, ConnectTrigger.SYSTEM)
        wait(1_000)
        assertTrue(controller.state.value is NoInternet)
        engine.works = true
        networks.status.value = Online(2)
        runCurrent()
        assertTrue(controller.state.value is Connecting)
        assertTrue(engine.isRunning)
    }

    @Test
    fun `a network without internet is tried again every minute at the latest`() = test { controller ->
        val session = connected(controller)
        repeat(5) { connector.attempts += { _, _ -> ConnectOutcome.NoInternet } }
        session.die()
        runCurrent()
        for ((index, pause) in listOf(15_000L, 30_000L, 60_000L, 60_000L).withIndex()) {
            assertEquals(NoInternet(holdsTraffic = true), controller.state.value)
            assertTrue(tunnelIsOpen)
            assertFalse(standby.isAwake)
            assertEquals("the phone may sleep meanwhile", pause, standby.alarms.last())
            wait(pause)
            assertEquals(index + 3, connector.requests.size)
        }
        connect(controller)
        assertEquals("trying again does not wait", 7, connector.requests.size)
    }

    @Test
    fun `without internet a first connect waits, too`() = test { controller ->
        connector.attempts += { _, _ -> ConnectOutcome.NoInternet }
        connector.attempts += succeeds(FakeSession())
        connect(controller)
        assertEquals(NoInternet(holdsTraffic = false), controller.state.value)
        wait(16_000)
        assertTrue(controller.state.value is Connected)
    }

    @Test
    fun `an exit country without exits is named while reconnecting, too`() = test { controller ->
        val session = connected(controller)
        connector.attempts += fails(ConnectOutcome.Failed(FailReason.NO_EXIT, 50, Transport.OBFS4, attempts = 1))
        session.die()
        wait(1_000)
        assertEquals(FailReason.NO_EXIT, controller.stateAs<Failed>().reason)
        assertTrue(controller.stateAs<Failed>().holdsTraffic)
        connect(controller)
        assertEquals("trying again does not wait", 3, connector.requests.size)
    }

    @Test
    fun `a change of network during an attempt starts over`() = test { controller ->
        connect(controller)
        networks.status.value = Online(2)
        wait(1_000)
        assertEquals(1, connector.cancelled)
        assertEquals(2, connector.requests.size)
        assertTrue(controller.state.value is Connecting)
    }

    @Test
    fun `losing the network while connected keeps the tunnel and reconnects when it is back`() = test { controller ->
        val session = connected(controller)
        networks.status.value = Offline
        wait(2_000)
        assertEquals(NoInternet(holdsTraffic = true), controller.state.value)
        assertTrue(session.stopped)
        assertTrue(tunnelIsOpen)

        networks.status.value = Online(2)
        connector.attempts += succeeds(FakeSession())
        runCurrent()
        assertTrue(controller.state.value is Reconnecting)
        wait(1_000)
        assertTrue(controller.state.value is Connected)
        assertEquals(listOf("establish 1", "start 1 on $port"), events)
    }

    @Test
    fun `a moment without network does not disturb the connection`() = test { controller ->
        val session = connected(controller)
        networks.status.value = Offline
        wait(500)
        networks.status.value = Online(1, captivePortal = true)
        wait(5_000)
        assertTrue(controller.state.value is Connected)
        assertFalse(session.stopped)
    }

    @Test
    fun `a new network ends a pause`() = test { controller ->
        connector.attempts += fails(nothingThere)
        connect(controller, ConnectTrigger.SYSTEM)
        wait(1_000)
        networks.status.value = Online(2)
        wait(1_000)
        assertEquals(2, connector.requests.size)
    }

    // While the phone sleeps

    @Test
    fun `an alarm ends a pause, and the phone stays awake only during an attempt`() = test { controller ->
        connector.attempts += fails(nothingThere)
        connect(controller, ConnectTrigger.SYSTEM)
        assertTrue(standby.isAwake)
        wait(1_000)
        assertFalse(standby.isAwake)
        assertEquals(15_000L, standby.alarms.last())

        standby.rings.emit(Unit)
        runCurrent()
        assertEquals(2, connector.requests.size)
        assertTrue(standby.isAwake)
    }

    @Test
    fun `an attempt that takes longer than the phone may stay awake goes on after an alarm or with the screen`() =
        test { controller ->
            connector.attempts += fails(nothingThere, afterMillis = 600_000)
            connect(controller, ConnectTrigger.SYSTEM)
            assertEquals(1, standby.awakeFor.size)
            val pause = standby.alarms.single() - standby.awakeFor.single()
            assertTrue("the alarm has to ring after the lock has ended", pause > 0)

            standby.rings.emit(Unit)
            runCurrent()
            assertEquals(2, standby.awakeFor.size)
            assertEquals("there is always a next alarm", 2, standby.alarms.size)
            standby.screenOn.emit(Unit)
            runCurrent()
            assertEquals(3, standby.awakeFor.size)
            assertEquals("it is still the same attempt", 1, connector.requests.size)

            wait(600_000)
            assertFalse(standby.isAwake)
            assertEquals("the next try is due", 15_000L, standby.alarms.last())
        }

    @Test
    fun `turning the screen on ends a pause, but not within fifteen seconds`() = test { controller ->
        repeat(3) { connector.attempts += fails(nothingThere, afterMillis = 0) }
        connect(controller, ConnectTrigger.SYSTEM)
        wait(15_000)
        assertEquals(2, connector.requests.size)

        standby.screenOn.emit(Unit) // the next try is due in 30 s
        wait(14_999)
        assertEquals(2, connector.requests.size)
        wait(1)
        assertEquals(3, connector.requests.size)

        wait(20_000) // of 60 s
        standby.screenOn.emit(Unit)
        runCurrent()
        assertEquals(4, connector.requests.size)
    }

    // Reconnecting on request

    @Test
    fun `reconnect starts over and lets nothing out meanwhile`() = test { controller ->
        val session = connected(controller)
        connector.attempts += succeeds(FakeSession())
        controller.reconnect()
        runCurrent()
        assertTrue(session.stopped)
        assertTrue(tunnelIsOpen)
        assertTrue(controller.stateAs<Connecting>().holdsTraffic)
        wait(1_000)
        assertTrue(controller.state.value is Connected)
    }

    @Test
    fun `a failed reconnect keeps the internet blocked`() = test { controller ->
        connected(controller)
        connector.attempts += fails(nothingThere)
        controller.reconnect()
        wait(1_000)
        assertTrue(controller.stateAs<Failed>().holdsTraffic)
        assertTrue(tunnelIsOpen)
        controller.disconnect()
        runCurrent()
        assertFalse(tunnelIsOpen)
    }

    @Test
    fun `what the system started goes on trying after a reconnect`() = test { controller ->
        connector.attempts += succeeds(FakeSession())
        connect(controller, ConnectTrigger.SYSTEM)
        wait(1_000)
        connector.attempts += fails(nothingThere)
        controller.reconnect()
        wait(1_000)
        assertEquals(2, connector.requests.size)
        wait(15_000)
        assertEquals(3, connector.requests.size)

        controller.disconnect()
        connector.attempts += fails(nothingThere)
        connect(controller)
        wait(600_000)
        assertTrue("a later connect by the user gives up again", controller.state.value is Failed)
    }

    @Test
    fun `the next try waits for the old one to end, however often somebody reconnects`() = test { controller ->
        var hasStopped = false
        connector.attempts += hangsAndStopsAfter(3_000) { hasStopped = true }
        connect(controller)
        repeat(3) {
            controller.reconnect()
            wait(500)
        }
        assertEquals("the old one still ends", 1, connector.requests.size)
        assertFalse(hasStopped)
        wait(2_000)
        assertTrue(hasStopped)
        assertEquals("only the last one is left", 2, connector.requests.size)
    }

    @Test
    fun `is off only when the old try has ended, even right after a reconnect`() = test { controller ->
        var hasStopped = false
        connector.attempts += hangsAndStopsAfter(3_000) { hasStopped = true }
        connect(controller)
        controller.reconnect()
        controller.disconnect()
        wait(1_000)
        assertEquals(ConnectionState.Disconnecting, controller.state.value)
        wait(2_500)
        assertTrue(hasStopped)
        assertEquals(Off, controller.state.value)
        assertEquals(1, connector.requests.size)
    }

    @Test
    fun `reconnect without a connection does nothing`() = test { controller ->
        controller.reconnect()
        runCurrent()
        assertEquals(Off, controller.state.value)
        assertFalse(controller.wanted)
    }

    // Ending

    @Test
    fun `disconnect works in every state`() {
        val waysIn = mapOf<String, suspend TestScope.(ConnectionController) -> Unit>(
            "Off" to { },
            "NeedsPermission" to { it.permissionNeeded() },
            "Preparing" to { controller ->
                connector.attempts += { _, _ -> delay(Long.MAX_VALUE); nothingThere }
                connect(controller)
            },
            "Connecting" to { connect(it) },
            "Checking" to { controller ->
                connector.attempts += hangs(ConnectProgress.Checking(Transport.OBFS4))
                connect(controller)
            },
            "Connected" to { connected(it) },
            "Reconnecting" to { connected(it).die() },
            "NoInternet" to { controller ->
                networks.status.value = Offline
                connect(controller)
                wait(1_000)
            },
            "Failed" to { controller ->
                connector.attempts += fails(nothingThere)
                connect(controller)
                wait(1_000)
            },
        )
        for ((name, goThere) in waysIn) {
            steps.clear()
            host.specs.clear()
            networks.status.value = Online(1)
            test { controller ->
                goThere(controller)
                runCurrent()
                assertEquals(name, controller.state.value::class.simpleName)
                controller.disconnect()
                runCurrent()
                assertEquals(name, Off, controller.state.value)
                assertFalse(name, tunnelIsOpen)
                assertFalse(name, controller.wanted)
                wait(600_000)
                assertEquals(name, Off, controller.state.value)
            }
        }
    }

    @Test
    fun `disconnecting takes at most five seconds and the next connect waits for the old Tor`() = test { controller ->
        val slow = connected(controller, FakeSession(stopMillis = 8_000))
        controller.disconnect()
        runCurrent()
        assertEquals(ConnectionState.Disconnecting, controller.state.value)
        assertFalse(tunnelIsOpen)
        wait(5_000)
        assertEquals(Off, controller.state.value)

        connect(controller)
        assertEquals(1, connector.requests.size)
        wait(3_000)
        assertTrue(slow.stopped)
        assertEquals(2, connector.requests.size)
        assertTrue(controller.state.value is Connecting)
    }

    @Test
    fun `connect right after disconnect connects again`() = test { controller ->
        val session = connected(controller)
        controller.disconnect()
        connect(controller)
        assertTrue(session.stopped)
        assertTrue(controller.state.value is Connecting)
        assertTrue(controller.wanted)
    }

    @Test
    fun `after a restart of the phone nothing is left to restore`() = test { controller ->
        connected(controller)
        assertTrue(controller.wanted)
        boot = 2
        assertFalse(controller.wanted)
    }

    @Test
    fun `a VPN that Android turns off ends everything`() = test { controller ->
        val session = connected(controller)
        controller.revoked()
        runCurrent()
        assertEquals(FailReason.VPN_TURNED_OFF, controller.stateAs<Failed>().reason)
        assertFalse(controller.stateAs<Failed>().holdsTraffic)
        assertTrue(session.stopped)
        assertFalse(tunnelIsOpen)
        assertFalse(controller.wanted)
        assertEquals(listOf(START_ID), host.released)
    }

    @Test
    fun `a service that is started with nothing to do stops again`() = test { controller ->
        controller.serviceStarted(host, START_ID)
        runCurrent()
        assertEquals(listOf(START_ID), host.released)
    }

    @Test
    fun `only the end of the current service ends the connection`() = test { controller ->
        connected(controller)
        controller.serviceGone(FakeHost(steps))
        runCurrent()
        assertTrue(controller.state.value is Connected)
        controller.serviceGone(host)
        runCurrent()
        assertEquals(Off, controller.state.value)
        assertFalse(tunnelIsOpen)
    }

    private companion object {
        const val START_ID = 7
    }
}
