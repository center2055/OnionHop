package io.github.center2055.onionhop.gallery

import android.os.SystemClock
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.widthIn
import androidx.compose.material3.BottomSheetDefaults
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.SemanticsActions
import androidx.compose.ui.test.hasSetTextAction
import androidx.compose.ui.test.hasText
import androidx.compose.ui.test.junit4.ComposeTestRule
import androidx.compose.ui.test.performSemanticsAction
import androidx.compose.ui.text.AnnotatedString
import androidx.test.platform.app.InstrumentationRegistry
import io.github.center2055.onionhop.AppScope
import io.github.center2055.onionhop.AttemptFailure
import io.github.center2055.onionhop.ConnectionState
import io.github.center2055.onionhop.ExitInfo
import io.github.center2055.onionhop.FailReason
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.connect.BridgeAnswer
import io.github.center2055.onionhop.core.Bootstrap
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.core.update.LatestVersion
import io.github.center2055.onionhop.engine.RouteHop
import io.github.center2055.onionhop.log.LogBook
import io.github.center2055.onionhop.look.AppLook
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.settings.ThemeSetting
import io.github.center2055.onionhop.ui.AppShell
import io.github.center2055.onionhop.ui.ConnectionActions
import io.github.center2055.onionhop.ui.Destination
import io.github.center2055.onionhop.ui.LockScreen
import io.github.center2055.onionhop.ui.Navigator
import io.github.center2055.onionhop.ui.about.AboutScreen
import io.github.center2055.onionhop.ui.apps.AppsContent
import io.github.center2055.onionhop.ui.apps.IconPlaceholder
import io.github.center2055.onionhop.ui.apps.InstalledApp
import io.github.center2055.onionhop.ui.bridge.BridgeScreen
import io.github.center2055.onionhop.ui.bridge.OwnBridgesScreen
import io.github.center2055.onionhop.ui.components.ScreenFrame
import io.github.center2055.onionhop.ui.components.SheetContent
import io.github.center2055.onionhop.ui.exit.ExitScreen
import io.github.center2055.onionhop.ui.home.FirstConnectDetails
import io.github.center2055.onionhop.ui.home.HomeScreen
import io.github.center2055.onionhop.ui.home.Notices
import io.github.center2055.onionhop.ui.home.RouteDetails
import io.github.center2055.onionhop.ui.home.routeSteps
import io.github.center2055.onionhop.ui.logs.LogsScreen
import io.github.center2055.onionhop.ui.settings.HideChoices
import io.github.center2055.onionhop.ui.settings.SettingsScreen
import io.github.center2055.onionhop.ui.theme.OnionHopTheme
import io.github.center2055.onionhop.vpn.AppRule
import java.time.Instant

/** One picture. [prepare] can use the screen like a user before it is taken. [hasBar]: with the bar of the app. */
internal class Shot(
    val name: String,
    val destination: Destination,
    val prepare: (ComposeTestRule) -> Unit = {},
    val hasBar: Boolean = true,
    val content: @Composable () -> Unit,
) {
    val isMain get() = destination in Destination.Top || destination == Destination.BRIDGE
}

@Composable
internal fun ShownScreen(shot: Shot, theme: ThemeSetting) = OnionHopTheme(theme, dynamicColour = false) {
    if (!shot.hasBar) {
        shot.content()
        return@OnionHopTheme
    }
    val navigator = remember {
        Navigator().apply {
            if (shot.destination !in Destination.Top) open(Destination.SETTINGS)
            open(shot.destination)
        }
    }
    AppShell(navigator) { destination, _ -> if (destination == shot.destination) shot.content() }
}

// No real address and no real app may get into the pictures.
private val settings = Settings(firstRunDone = true, tileOffered = true)
private val route = listOf(RouteHop(null, null), RouteHop(null, "fr"), RouteHop(null, "se"))

/** A beta, because its name is the longest that Home has to find room for. */
internal val newVersion = LatestVersion(3_14_00_12, "3.14.0-beta.12")

private object NoActions : ConnectionActions {
    override fun connect() = Unit
    override fun disconnect() = Unit
    override fun reconnect() = Unit
    override fun newIdentity() = Unit
    override suspend fun route() = route
    override suspend fun likelyCountry() = "IR"
    override suspend fun askForBridges() = BridgeAnswer.Unreachable
}

private fun connected() = ConnectionState.Connected(
    SystemClock.elapsedRealtime() - 12 * 60_000, Transport.SNOWFLAKE, ExitInfo("192.0.2.7", "se"), AppScope.All,
)

private fun home(
    name: String,
    settings: Settings = io.github.center2055.onionhop.gallery.settings,
    notices: Notices = Notices(),
    state: () -> ConnectionState,
) = Shot(name, Destination.HOME) { Home(remember { state() }, settings, notices) }

@Composable
private fun Home(state: ConnectionState, settings: Settings, notices: Notices = Notices()) = HomeScreen(
    state, lockdown = false, needsReconnect = false, NoActions, settings, onChange = {}, onOpen = {}, notices,
)

internal val shots: List<Shot> = listOf(
    home("home-off") { ConnectionState.Off },
    home("home-connecting") {
        ConnectionState.Connecting(
            Transport.SNOWFLAKE, attempt = 2, attempts = 4, Bootstrap(46, "loading_descriptors"),
            AttemptFailure(Transport.WEBTUNNEL, 5), holdsTraffic = false,
        )
    },
    home("home-checking") { ConnectionState.Checking(Transport.SNOWFLAKE, holdsTraffic = false) },
    home("home-connected", state = ::connected),
    home("home-connected-first-time", settings.copy(tileOffered = false), state = ::connected),
    home("home-private-dns-blocks") { connected().copy(namesBlocked = true) },
    home("home-private-dns-blocks-some") { connected().copy(namesBlocked = true, scope = AppScope.Only(3)) },
    home("home-connected-new-version", notices = Notices(newVersion = newVersion), state = ::connected),
    home("home-reconnecting") { ConnectionState.Reconnecting(Transport.SNOWFLAKE, Bootstrap(30, "loading_status")) },
    home("home-no-internet") { ConnectionState.NoInternet(holdsTraffic = false) },
    home("home-failed-blocked") {
        ConnectionState.Failed(FailReason.NOTHING_GOT_THROUGH, 46, Transport.SNOWFLAKE, 4, holdsTraffic = true)
    },
    home("home-failed-clock") {
        ConnectionState.Failed(FailReason.WRONG_CLOCK, 10, Transport.DIRECT, 1, holdsTraffic = false)
    },
    Shot("home-first-run", Destination.HOME) {
        WithSheet(stringResource(R.string.home_first_title), { Home(ConnectionState.Off, Settings()) }) {
            FirstConnectDetails("ir", onChooseCountry = {}, onContinue = {})
        }
    },
    Shot("home-route", Destination.HOME) {
        val state = remember { connected() }
        WithSheet(stringResource(R.string.home_route), { Home(state, settings) }) {
            RouteDetails(state, routeSteps(route, state.transport), canRenew = true, onNewIdentity = {})
        }
    },
    Shot("apps", Destination.APPS) {
        ScreenFrame(stringResource(R.string.apps_title)) { padding ->
            AppsContent(
                apps, AppRule.Only(setOf("com.example.chat", "com.example.news")), blocksOthers = false,
                onModeChange = {}, onAppChange = { _, _ -> }, icon = { IconPlaceholder() }, padding,
            )
        }
    },
    Shot("settings", Destination.SETTINGS) { SettingsScreen(settings, onChange = {}, onOpen = {}) },
    Shot("bridge", Destination.BRIDGE) {
        BridgeScreen(needsReconnect = false, NoActions, settings, onChange = {}, onOpen = {}, onBack = {})
    },
    Shot("bridge-reconnect", Destination.BRIDGE) {
        BridgeScreen(needsReconnect = true, NoActions, settings, onChange = {}, onOpen = {}, onBack = {})
    },
    Shot("own-bridges-none", Destination.OWN_BRIDGES) {
        OwnBridgesScreen(needsReconnect = false, NoActions, settings, onChange = {}, onBack = {})
    },
    Shot("own-bridges", Destination.OWN_BRIDGES, prepare = ::addDamagedBridge) {
        val used = settings.copy(useOwnBridges = true, ownBridges = GOOD_BRIDGE)
        OwnBridgesScreen(needsReconnect = false, NoActions, used, onChange = {}, onBack = {})
    },
    Shot("exit", Destination.EXIT) { ExitScreen(settings.copy(exitCountry = "se"), onChange = {}, onBack = {}) },
    Shot("hide", Destination.HIDE) {
        HideChoices(
            AppLook.ONIONHOP, onLook = {}, asksForScreenLock = false, onAskForScreenLock = {}, hasScreenLock = false,
            onBack = {},
        )
    },
    Shot("hide-hidden", Destination.HIDE) {
        HideChoices(
            AppLook.NOTES, onLook = {}, asksForScreenLock = true, onAskForScreenLock = {}, hasScreenLock = true,
            onBack = {},
        )
    },
    Shot("locked", Destination.HOME, hasBar = false) { LockScreen(AppLook.WEATHER, onUnlock = {}) },
    Shot("logs", Destination.LOGS) { LogsScreen(remember { exampleLog() }, onBack = {}) },
    Shot("about", Destination.ABOUT) { AboutScreen(torVersion = "0.4.9.18", onOpen = {}, onBack = {}) },
    Shot("about-new-version", Destination.ABOUT) {
        AboutScreen(torVersion = "0.4.9.18", onOpen = {}, onBack = {}, newVersion)
    },
)

private val apps = listOf(
    InstalledApp("Bank", "com.example.bank", isSystem = false),
    InstalledApp("Browser", "com.example.browser", isSystem = false),
    InstalledApp("Chat", "com.example.chat", isSystem = false),
    InstalledApp("Maps", "com.example.maps", isSystem = false),
    InstalledApp("News", "com.example.news", isSystem = false),
    InstalledApp("Tor Browser", "org.torproject.torbrowser", isSystem = false),
    InstalledApp("Updater", "com.example.updater", isSystem = true),
)

private val GOOD_BRIDGE =
    "obfs4 192.0.2.10:443 0123456789ABCDEF0123456789ABCDEF01234567 cert=${"A".repeat(70)} iat-mode=0"

private fun addDamagedBridge(rule: ComposeTestRule) {
    val add = InstrumentationRegistry.getInstrumentation().targetContext.getString(R.string.own_bridges_add)
    rule.onNode(hasSetTextAction())
        .performSemanticsAction(SemanticsActions.SetText) { it(AnnotatedString("obfs4 192.0.2.11 0123456789")) }
    rule.mainClock.advanceTimeByFrame()
    rule.onNode(hasText(add)).performSemanticsAction(SemanticsActions.OnClick)
}

private fun exampleLog(): LogBook {
    var seconds = 0L
    return LogBook(now = { Instant.ofEpochSecond(1_767_225_600 + seconds++) }).apply {
        add("Smart Connect plans for IR (SETTING)")
        add("Trying Snowflake, 1 of 4")
        listOf(5, 10, 30, 50, 75, 90, 100).forEach { add("Tor: Bootstrapped $it%") }
        add("Websites load through Tor")
    }
}

/** Looks like the real sheet, which is a window of its own and would not get into the picture. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun WithSheet(title: String, screen: @Composable () -> Unit, content: @Composable ColumnScope.() -> Unit) =
    Box(Modifier.fillMaxSize()) {
        screen()
        Box(Modifier.fillMaxSize().background(BottomSheetDefaults.ScrimColor))
        Surface(
            Modifier.align(Alignment.BottomCenter).widthIn(max = BottomSheetDefaults.SheetMaxWidth),
            shape = BottomSheetDefaults.ExpandedShape,
            color = MaterialTheme.colorScheme.background,
        ) {
            Column(horizontalAlignment = Alignment.CenterHorizontally) {
                BottomSheetDefaults.DragHandle()
                SheetContent(title, content)
            }
        }
    }
