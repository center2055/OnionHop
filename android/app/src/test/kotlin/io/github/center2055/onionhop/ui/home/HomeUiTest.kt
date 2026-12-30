package io.github.center2055.onionhop.ui.home

import io.github.center2055.onionhop.AppScope
import io.github.center2055.onionhop.AttemptFailure
import io.github.center2055.onionhop.ConnectionState
import io.github.center2055.onionhop.ExitInfo
import io.github.center2055.onionhop.FailReason
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.core.Bootstrap
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.settings.ConnectionMode
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.settings.vpnOptions
import io.github.center2055.onionhop.ui.home.HomeText.Part
import io.github.center2055.onionhop.ui.home.HomeText.Words
import io.github.center2055.onionhop.vpn.AppRule
import io.github.center2055.onionhop.vpn.toScope
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class HomeUiTest {
    private val someApps = Settings(apps = AppRule.Only(setOf("a")))

    private fun ui(state: ConnectionState, settings: Settings = Settings(), lockdown: Boolean = false) =
        homeUi(state, settings, settings.vpnOptions { true }.apps.toScope(), lockdown)

    private fun connecting(percent: Int, holdsTraffic: Boolean = false, lastFailure: AttemptFailure? = null) =
        ConnectionState.Connecting(Transport.SNOWFLAKE, 2, 4, Bootstrap(percent, "conn"), lastFailure, holdsTraffic)

    private fun connected(exit: ExitInfo? = null, scope: AppScope = AppScope.All) =
        ConnectionState.Connected(1_000, Transport.SNOWFLAKE, exit, scope)

    private fun failed(reason: FailReason, percent: Int = 0, attempts: Int = 0, holdsTraffic: Boolean = false) =
        ConnectionState.Failed(reason, percent, Transport.OBFS4.takeIf { attempts > 0 }, attempts, holdsTraffic)

    private fun proxyConnected(scope: AppScope = AppScope.All, lan: Boolean = false) =
        ConnectionState.Connected(1_000, Transport.SNOWFLAKE, null, scope, mode = ConnectionMode.PROXY, proxyLan = lan)

    private fun HomeUi.steps() = rows.filterIsInstance<HomeRow.Step>().map { it.step }

    @Test
    fun `at rest Home says that Tor is not used and shows the choices`() {
        val ui = ui(ConnectionState.Off, Settings(exitCountry = "se"))
        assertEquals(R.string.home_off, ui.title)
        assertEquals(Words(R.string.home_off_sentence), ui.sentence)
        assertEquals(HomeButton.CONNECT, ui.button)
        val rows = listOf(HomeRow.Bridge(Words(R.string.bridge_automatic)), HomeRow.ExitChoice("se"))
        assertEquals(rows, ui.rows)
    }

    @Test
    fun `the bridge row names what the user has chosen`() {
        fun bridge(settings: Settings) = ui(ConnectionState.Off, settings).rows.first()
        val line = "obfs4 192.0.2.10:443 0123456789ABCDEF0123456789ABCDEF01234567 " +
            "cert=" + "A".repeat(70) + " iat-mode=0"

        assertEquals(
            HomeRow.Bridge(Words(R.string.transport_meek)), bridge(Settings(transport = Transport.MEEK)),
        )
        assertEquals(
            HomeRow.Bridge(Words(R.string.bridge_own)),
            bridge(Settings(transport = Transport.MEEK, useOwnBridges = true, ownBridges = line)),
        )
        // Smart Connect takes over if no line of the user is valid.
        assertEquals(
            HomeRow.Bridge(Words(R.string.bridge_automatic)),
            bridge(Settings(useOwnBridges = true, ownBridges = "nonsense")),
        )
    }

    @Test
    fun `the bridge row tells when the connection does not use the new choice yet`() {
        val states = listOf(connecting(10), connected(), ConnectionState.Reconnecting(Transport.SNOWFLAKE, null))
        for (state in states) for (needsReconnect in listOf(true, false)) {
            val ui = homeUi(state, Settings(), AppScope.All, lockdown = false, needsReconnect)
            assertEquals(needsReconnect, ui.rows.filterIsInstance<HomeRow.Bridge>().single().needsReconnect)
        }
    }

    @Test
    fun `a missing permission is explained`() {
        val ui = ui(ConnectionState.NeedsPermission)
        assertEquals(R.string.home_permission, ui.title)
        assertEquals(HomeButton.CONTINUE, ui.button)
    }

    @Test
    fun `connecting shows the step, the attempt and why the last one ended`() {
        val ui = ui(connecting(46, lastFailure = AttemptFailure(Transport.WEBTUNNEL, 5)))
        assertEquals(R.string.home_connecting, ui.title)
        assertEquals(Words(R.string.home_step_relays), ui.sentence)
        assertEquals(46, ui.percent)
        assertEquals(HomeButton.CANCEL, ui.button)
        assertEquals(2, ui.attempt)
        assertEquals(
            HomeRow.Bridge(Words(R.string.home_attempt, Part.Way(Transport.SNOWFLAKE), Part.Number(2), Part.Number(4))),
            ui.rows.first(),
        )
        assertEquals(
            Words(
                R.string.home_attempt_stopped,
                Part.Way(Transport.WEBTUNNEL), Part.Percent(5), Part.Way(Transport.SNOWFLAKE),
            ),
            ui.notes.first(),
        )
    }

    @Test
    fun `every percent has a step`() {
        val expected = mapOf(
            5 to R.string.home_step_looking, 10 to R.string.home_step_found, 14 to R.string.home_step_found,
            20 to R.string.home_step_network, 25 to R.string.home_step_network, 50 to R.string.home_step_relays,
            75 to R.string.home_step_route, 100 to R.string.home_step_route,
        )
        for ((percent, step) in expected) assertEquals("$percent", Words(step), ui(connecting(percent)).sentence)
        assertEquals(Words(R.string.home_step_starting, Part.Way(Transport.SNOWFLAKE)), ui(connecting(1)).sentence)
        val vanilla = connecting(1).copy(transport = Transport.VANILLA)
        assertEquals("nothing else starts", Words(R.string.home_step_starting_tor), ui(vanilla).sentence)
    }

    @Test
    fun `until Tor is ready Home says what the apps use meanwhile`() {
        fun states(holds: Boolean) = listOf(
            ConnectionState.Preparing(holds), connecting(30, holds), ConnectionState.Checking(Transport.DIRECT, holds),
        )
        for (state in states(false)) {
            assertEquals(Words(R.string.home_meanwhile_normal), ui(state).notes.last())
        }
        for (state in states(true)) {
            assertEquals(Words(R.string.home_meanwhile_blocked_all), ui(state).notes.last())
            assertEquals(Words(R.string.home_meanwhile_blocked_some), ui(state, someApps).notes.last())
        }
    }

    @Test
    fun `connected says which apps go through Tor`() {
        fun sentence(scope: AppScope) = ui(connected(scope = scope)).sentence
        assertEquals(Words(R.string.home_connected_all), sentence(AppScope.All))
        assertEquals(Words(R.string.home_connected_all), sentence(AppScope.Except(0)))
        assertEquals(HomeText.Count(R.plurals.home_connected_only, 3), sentence(AppScope.Only(3)))
        assertEquals(HomeText.Count(R.plurals.home_connected_except, 1), sentence(AppScope.Except(1)))
    }

    @Test
    fun `connected shows the exit as soon as it is known`() {
        val exit = ExitInfo("203.0.113.7", "se")
        assertTrue(HomeRow.Exit(exit) in ui(connected(exit)).rows)
        assertTrue(HomeRow.ExitChoice("de", lookingUp = true) in ui(connected(), Settings(exitCountry = "de")).rows)
        assertEquals(1_000L, ui(connected()).connectedSince)
    }

    @Test
    fun `while names are blocked Home says why the apps do not load, and what helps`() {
        val exit = ExitInfo("203.0.113.7", "se")
        val ui = ui(connected(exit).copy(namesBlocked = true))
        assertEquals(R.string.home_private_dns, ui.title)
        assertEquals(Words(R.string.home_private_dns_all), ui.sentence)
        assertEquals(HomeButton.DISCONNECT, ui.button)
        assertEquals(HomeRow.Step(NextStep.PRIVATE_DNS), ui.rows.first())
        assertTrue(HomeRow.Exit(exit) in ui.rows)
        assertNull("that would sound as if all was well", ui.connectedSince)

        for (scope in listOf(AppScope.Only(1), AppScope.Except(2))) {
            val some = ui(connected(exit, scope).copy(namesBlocked = true))
            assertEquals("$scope", Words(R.string.home_private_dns_some), some.sentence)
        }
    }

    @Test
    fun `the browser check is offered only while connected`() {
        assertTrue(HomeRow.BrowserCheck(allApps = true) in ui(connected()).rows)
        assertTrue(HomeRow.BrowserCheck(allApps = false) in ui(connected(scope = AppScope.Only(1))).rows)
        assertTrue(ui(proxyConnected()).rows.none { it is HomeRow.BrowserCheck })
        val others = listOf(ConnectionState.Off, connecting(100), ConnectionState.Reconnecting(Transport.DIRECT, null))
        for (state in others) assertTrue(ui(state).rows.none { it is HomeRow.BrowserCheck })
    }

    @Test
    fun `proxy only says that apps stay on their normal connection and names the ports`() {
        val ui = ui(proxyConnected())
        assertEquals(Words(R.string.home_connected_proxy), ui.sentence)
        assertEquals(HomeProxy(9050, 9080, lan = false), ui.proxy)
        assertTrue(ui.notes.isEmpty())
    }

    @Test
    fun `proxy only with LAN says that other devices can use the proxy`() {
        val ui = ui(proxyConnected(lan = true))
        assertEquals(HomeProxy(9050, 9080, lan = true), ui.proxy)
        assertEquals(listOf(Words(R.string.home_proxy_lan)), ui.notes)
    }

    @Test
    fun `VPN plus proxy keeps the app sentence and adds the proxy ports`() {
        val state = ConnectionState.Connected(
            1_000, Transport.SNOWFLAKE, null, AppScope.All, mode = ConnectionMode.VPN_AND_PROXY,
        )
        val ui = ui(state)
        assertEquals(Words(R.string.home_connected_all), ui.sentence)
        assertTrue(HomeRow.BrowserCheck(allApps = true) in ui.rows)
        assertEquals(HomeProxy(9050, 9080, lan = false), ui.proxy)
        assertTrue(ui.notes.isEmpty())
    }

    @Test
    fun `VPN only says nothing about the proxy`() {
        val ui = ui(connected())
        assertTrue(ui.notes.isEmpty())
        assertNull(ui.proxy)
    }

    @Test
    fun `proxy only takes the ports of the live connection`() {
        val state = ConnectionState.Connected(
            1_000, Transport.SNOWFLAKE, null, AppScope.All, mode = ConnectionMode.PROXY, proxyLan = true,
            proxySocksPort = 10000, proxyHttpPort = 10080,
        )
        assertEquals(HomeProxy(10000, 10080, lan = true), ui(state).proxy)
    }

    @Test
    fun `a LAN proxy shows the network address only when one exists`() {
        val lan = HomeProxy(9050, 9080, lan = true, lanAddress = "192.0.2.5")
        assertEquals("192.0.2.5", lan.socksHost)
        assertEquals("192.0.2.5", lan.httpHost)
        assertFalse(lan.isLanAddressMissing)

        val missing = HomeProxy(9050, 9080, lan = true)
        assertEquals("127.0.0.1", missing.socksHost)
        assertTrue(missing.isLanAddressMissing)
    }

    @Test
    fun `reconnecting says that nothing gets out and how to end that`() {
        val state = ConnectionState.Reconnecting(Transport.MEEK, Bootstrap(30, "loading_status"))
        assertEquals(Words(R.string.home_reconnecting_all), ui(state).sentence)
        assertEquals(Words(R.string.home_reconnecting_some), ui(state, someApps).sentence)
        assertEquals(HomeButton.DISCONNECT, ui(state).button)
        assertEquals(listOf(Words(R.string.home_disconnect_releases)), ui(state).notes)
    }

    @Test
    fun `reconnecting in proxy mode promises no blocked apps`() {
        val state = ConnectionState.Reconnecting(
            Transport.MEEK, Bootstrap(30, "loading_status"), ConnectionMode.PROXY,
        )
        assertEquals(Words(R.string.home_reconnecting_proxy), ui(state).sentence)
        assertTrue(ui(state).notes.isEmpty())
    }

    @Test
    fun `a taken proxy port names the port and what to do`() {
        val state = ConnectionState.Failed(
            FailReason.PROXY_PORT_TAKEN, 0, null, 0, holdsTraffic = false, proxyPort = 9080,
        )
        val ui = ui(state)
        assertEquals(Words(R.string.home_failed_proxy_port, Part.Number(9080)), ui.sentence)
        assertEquals(HomeButton.TRY_AGAIN, ui.button)
    }

    @Test
    fun `without internet Home says whether the apps are blocked`() {
        val open = ui(ConnectionState.NoInternet(holdsTraffic = false))
        assertEquals(HomeButton.CANCEL, open.button)
        assertEquals(listOf(NextStep.CHECK_INTERNET), open.steps())
        assertFalse(Words(R.string.home_blocked_all) in open.notes)

        val blocked = ui(ConnectionState.NoInternet(holdsTraffic = true))
        assertEquals(HomeButton.DISCONNECT, blocked.button)
        assertTrue(Words(R.string.home_blocked_all) in blocked.notes)
    }

    @Test
    fun `disconnecting takes no further orders`() {
        assertEquals(HomeButton.DISCONNECTING, ui(ConnectionState.Disconnecting).button)
    }

    @Test
    fun `a failure always says what happens to the traffic and offers a way out`() {
        for (reason in FailReason.entries) {
            val open = ui(failed(reason))
            assertEquals("$reason", Words(R.string.home_off_sentence), open.notes.last())
            assertFalse("$reason", open.offersDisconnect)
            assertTrue("$reason", open.button.strong && open.rows.isNotEmpty() && open.steps().size <= 3)

            val blocked = ui(failed(reason, holdsTraffic = true))
            assertEquals("$reason", Words(R.string.home_blocked_all), blocked.notes.last())
            assertTrue("$reason", blocked.offersDisconnect)
        }
    }

    @Test
    fun `the furthest percent tells what was in the way`() {
        val expected = mapOf(
            0 to R.string.home_cause_no_answer, 2 to R.string.home_cause_not_started,
            5 to R.string.home_cause_not_reached, 14 to R.string.home_cause_cut, 100 to R.string.home_cause_no_websites,
        )
        for ((percent, cause) in expected) {
            val ui = ui(failed(FailReason.NOTHING_GOT_THROUGH, percent, attempts = 4))
            assertEquals("$percent", Words(cause), ui.notes.first())
            assertEquals(HomeText.Count(R.plurals.home_failed_ways, 4), ui.sentence)
        }
        val slow = ui(failed(FailReason.NOTHING_GOT_THROUGH, 46, attempts = 1))
        assertEquals(Words(R.string.home_cause_slow, Part.Percent(46)), slow.notes.first())
        assertEquals(Words(R.string.home_failed_way, Part.Way(Transport.OBFS4)), slow.sentence)
    }

    @Test
    fun `offers the other own bridges when the picked one does not get through`() {
        val line = "obfs4 192.0.2.10:443 0123456789ABCDEF0123456789ABCDEF01234567 cert=" + "A".repeat(70) + " iat-mode=0"
        val all = Settings(useOwnBridges = true, ownBridges = "$line\n" + line.replace("2.10:", "2.11:"))
        fun steps(settings: Settings) = ui(failed(FailReason.NOTHING_GOT_THROUGH, percent = 2), settings).steps()

        val picked = all.copy(chosenBridges = setOf(line))
        assertEquals(listOf(NextStep.OTHER_OWN_BRIDGE, NextStep.LET_APP_CHOOSE, NextStep.OPEN_LOG), steps(picked))
        assertEquals("all were tried", NextStep.ASK_TOR, steps(all).first())
        val both = all.copy(chosenBridges = all.ownBridges.lines().toSet())
        assertEquals("all were picked", NextStep.ASK_TOR, steps(both).first())
        assertEquals("not in use", NextStep.ASK_TOR, steps(picked.copy(useOwnBridges = false)).first())
    }

    @Test
    fun `each failure offers what helps against it`() {
        fun first(reason: FailReason, percent: Int = 0) = ui(failed(reason, percent)).steps().firstOrNull()
        assertEquals(NextStep.CHECK_INTERNET, first(FailReason.NOTHING_GOT_THROUGH))
        assertEquals(NextStep.ASK_TOR, first(FailReason.NOTHING_GOT_THROUGH, percent = 5))
        assertEquals(NextStep.ADD_BRIDGES, first(FailReason.NO_BRIDGES))
        assertEquals(NextStep.OTHER_EXIT, first(FailReason.NO_EXIT))
        assertEquals(NextStep.SET_CLOCK, first(FailReason.WRONG_CLOCK))
        assertEquals(NextStep.VPN_SETTINGS, first(FailReason.OTHER_VPN_ALWAYS_ON))
        assertEquals(NextStep.GET_APP_FILE, first(FailReason.WRONG_APP_FILE))
        assertEquals(NextStep.OPEN_LOG, first(FailReason.INTERNAL))
        assertNull(first(FailReason.PERMISSION_DECLINED))
    }

    @Test
    fun `who has chosen a way by hand is offered the automatic one`() {
        val state = failed(FailReason.NOTHING_GOT_THROUGH, percent = 5, attempts = 1)
        assertTrue(NextStep.OTHER_BRIDGE in ui(state).steps())
        assertTrue(NextStep.LET_APP_CHOOSE in ui(state, Settings(transport = Transport.MEEK)).steps())
    }

    @Test
    fun `no text promises a normal connection while Android blocks everything without the VPN`() {
        val lockdown = Words(R.string.home_lockdown)
        assertEquals(listOf(lockdown), ui(ConnectionState.Off, lockdown = true).notes)
        assertEquals(Words(R.string.home_meanwhile_blocked_all), ui(connecting(10), lockdown = true).notes.last())
        val reconnecting = ConnectionState.Reconnecting(Transport.SNOWFLAKE, bootstrap = null)
        assertEquals(listOf(lockdown), ui(reconnecting, lockdown = true).notes)
        assertEquals(lockdown, ui(failed(FailReason.TOR_STOPPED), lockdown = true).notes.last())
    }

    @Test
    fun `a VPN that was turned off is not called a failed connection`() {
        val ui = ui(failed(FailReason.VPN_TURNED_OFF))
        assertEquals(R.string.home_off, ui.title)
        assertEquals(HomeButton.CONNECT, ui.button)
    }

    @Test
    fun `the usual Home has the same rows as a connection before and after its exit is known`() {
        for (settings in listOf(Settings(), Settings(exitCountry = "nl"))) {
            val connected = listOf(null, ExitInfo("192.0.2.7", "se")).map {
                homeUi(connected(it, AppScope.Only(3)), settings, AppScope.Only(3), lockdown = false)
            }
            val usual = usualUi(settings, AppScope.Only(3))
            assertEquals(connected.map { ui -> ui.rows.map { it::class } }, usual.map { ui -> ui.rows.map { it::class } })
            assertEquals(connected.map { it.sentence }, usual.map { it.sentence })
            assertTrue(usual.all { it.rowsAboveBridge == listOf(HomeRow.Route) })
        }
        assertEquals(emptyList<HomeRow>(), ui(ConnectionState.Off).rowsAboveBridge)
    }
}
