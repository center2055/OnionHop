package io.github.center2055.onionhop.gallery

import android.content.res.Configuration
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
import androidx.compose.ui.test.SemanticsMatcher
import androidx.compose.ui.test.hasScrollToIndexAction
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
import io.github.center2055.onionhop.connect.CheckedBridge
import io.github.center2055.onionhop.connect.RefreshState
import io.github.center2055.onionhop.connect.ScanPhase
import io.github.center2055.onionhop.connect.ScanState
import io.github.center2055.onionhop.connect.UpdateStatus
import io.github.center2055.onionhop.core.Bootstrap
import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.core.bridge.CheckMemory
import io.github.center2055.onionhop.core.bridge.LastCheck
import io.github.center2055.onionhop.core.bridge.readBridgeList
import io.github.center2055.onionhop.core.update.LatestVersion
import io.github.center2055.onionhop.engine.RouteHop
import io.github.center2055.onionhop.log.LogBook
import io.github.center2055.onionhop.look.AppLook
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.settings.ThemeSetting
import io.github.center2055.onionhop.settings.ownBridgeLines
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
import io.github.center2055.onionhop.ui.bridge.KnownLists
import io.github.center2055.onionhop.ui.bridge.OwnBridgesContent
import io.github.center2055.onionhop.ui.bridge.ScanContent
import io.github.center2055.onionhop.ui.bridge.inputIndex
import io.github.center2055.onionhop.ui.components.ScreenFrame
import io.github.center2055.onionhop.ui.components.SheetContent
import io.github.center2055.onionhop.ui.exit.ExitScreen
import io.github.center2055.onionhop.ui.home.FirstConnectDetails
import io.github.center2055.onionhop.ui.home.HomeScreen
import io.github.center2055.onionhop.ui.home.Notices
import io.github.center2055.onionhop.ui.home.RouteDetails
import io.github.center2055.onionhop.ui.home.TrafficNow
import io.github.center2055.onionhop.ui.home.routeSteps
import io.github.center2055.onionhop.ui.logs.LogsScreen
import io.github.center2055.onionhop.ui.settings.HideChoices
import io.github.center2055.onionhop.ui.settings.SettingsScreen
import io.github.center2055.onionhop.ui.theme.OnionHopTheme
import io.github.center2055.onionhop.vpn.AppRule
import io.github.center2055.onionhop.vpn.Traffic
import io.github.center2055.onionhop.vpn.TrafficReading
import java.time.Instant
import java.util.concurrent.atomic.AtomicLong

/**
 * One picture. [prepare] can use the screen like a user before it is taken. [hasBar]: with the bar of the app.
 * [isTight]: the narrowest phones have hardly any room for it.
 */
internal class Shot(
    val name: String,
    val destination: Destination,
    val prepare: (ComposeTestRule) -> Unit = {},
    val hasBar: Boolean = true,
    val isTight: Boolean = false,
    val content: @Composable () -> Unit,
) {
    val isMain get() = destination in Destination.Top + listOf(Destination.BRIDGE, Destination.SCAN, Destination.OWN_BRIDGES)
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

private val seconds = AtomicLong()

/** A busy connection, a second later each time. */
private fun trafficSoFar() = seconds.incrementAndGet().let {
    TrafficReading(Traffic(sent = 2_140_000 + it * 84_000, received = 32_800_000 + it * 1_240_000), it * 1_000)
}

private fun trafficNow() = TrafficNow(Traffic(84_000, 1_240_000), Traffic(2_140_000, 32_800_000))

private object NoActions : ConnectionActions {
    override fun connect() = Unit
    override fun disconnect() = Unit
    override fun reconnect() = Unit
    override fun newIdentity() = Unit
    override suspend fun route() = route
    override suspend fun traffic() = trafficSoFar()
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
) = Shot(name, Destination.HOME) { HomeIn(remember { state() }, settings, notices) }

@Composable
internal fun HomeIn(state: ConnectionState, settings: Settings, notices: Notices = Notices()) = HomeScreen(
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
        WithSheet(stringResource(R.string.home_first_title), { HomeIn(ConnectionState.Off, Settings()) }) {
            FirstConnectDetails("ir", Settings(), onChooseCountry = {}, onContinue = {})
        }
    },
    Shot("home-route", Destination.HOME) {
        val state = remember { connected() }
        WithSheet(stringResource(R.string.home_route), { HomeIn(state, settings) }) {
            RouteDetails(state, routeSteps(route, state.transport), ::trafficNow, canRenew = true, onNewIdentity = {})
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
        OwnBridges(settings)
    },
    Shot("own-bridges", Destination.OWN_BRIDGES, prepare = ::addDamagedBridge) {
        OwnBridges(settings.copy(useOwnBridges = true, ownBridges = GOOD_BRIDGE))
    },
    Shot("own-bridges-checked", Destination.OWN_BRIDGES, prepare = ::scrollDown) {
        OwnBridges(ownSettings, checked)
    },
    Shot("own-bridges-several", Destination.OWN_BRIDGES) {
        OwnBridges(ownSettings.copy(chosenBridges = checkedBridges.take(2).map { it.bridge.raw }.toSet()), checked)
    },
    // Scrolled to the vanilla bridge, as the one from the scan below.
    Shot("own-bridges-vanilla", Destination.OWN_BRIDGES, prepare = { it.scrollTo(7) }, isTight = true) {
        OwnBridges(ownSettings, checked)
    },
    Shot("own-bridges-connecting", Destination.OWN_BRIDGES) {
        val attempt = ConnectionState.Connecting(
            Transport.OBFS4, attempt = 1, attempts = 1, Bootstrap(2, "conn_pt"), lastFailure = null, holdsTraffic = false,
        )
        OwnBridges(ownSettings.copy(chosenBridges = setOf(checkedBridges[1].bridge.raw)), checked, attempt)
    },
    Shot("own-bridges-failed", Destination.OWN_BRIDGES) {
        val failure = ConnectionState.Failed(FailReason.NOTHING_GOT_THROUGH, 2, Transport.OBFS4, 1, holdsTraffic = true)
        OwnBridges(ownSettings.copy(chosenBridges = setOf(checkedBridges[1].bridge.raw)), checked, failure)
    },
    Shot("scan-start", Destination.SCAN) { Scan(ScanState()) },
    Shot("scan-vanilla", Destination.SCAN, prepare = ::chooseVanilla, isTight = true) { Scan(ScanState()) },
    Shot("scan-running", Destination.SCAN) { Scan(found.copy(phase = ScanPhase.RUNNING, results = found.results.drop(24))) },
    Shot("scan-results", Destination.SCAN) { Scan(found, KnownLists(System.currentTimeMillis(), RefreshState.READY)) },
    Shot("scan-results-vanilla", Destination.SCAN, prepare = { it.scrollTo(5) }, isTight = true) { Scan(found) },
    Shot("scan-only-vanilla", Destination.SCAN) {
        Scan(ScanState(ScanPhase.DONE, SCANNED + 1, silent + CheckedBridge(vanilla(13), true, 62)))
    },
    Shot("scan-lists", Destination.SCAN, prepare = ::scrollDown) {
        Scan(found, KnownLists(LONG_AGO, RefreshState.RUNNING), needsReconnect = true)
    },
    Shot("scan-nothing", Destination.SCAN) {
        Scan(ScanState(ScanPhase.DONE, SCANNED, silent), settings = settings.copy(transport = Transport.OBFS4))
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
    Shot("about", Destination.ABOUT) {
        AboutScreen(torVersion = "0.4.9.18", onOpen = {}, onBack = {}, updateStatus = UpdateStatus.READY)
    },
    Shot("about-asking", Destination.ABOUT) {
        AboutScreen(torVersion = "0.4.9.18", onOpen = {}, onBack = {}, updateStatus = UpdateStatus.ASKING)
    },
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

/** Whatever [number] says, the address is one for examples. */
private fun obfs4(number: Int) = bridge(GOOD_BRIDGE.replace("192.0.2.10", "192.0.2.$number"))

internal fun vanilla(number: Int) = bridge("192.0.2.$number:9001 0123456789ABCDEF0123456789ABCDEF01234567")

private fun webtunnel(name: String) =
    bridge("webtunnel [2001:db8::1]:443 0123456789ABCDEF0123456789ABCDEF01234567 url=https://$name/path ver=0.0.3")

private fun bridge(line: String): BridgeLine = readBridgeList(line).single()

private const val SCANNED = 120
private const val LONG_AGO = 1_767_225_600_000

private val silent = (1..SCANNED).map { CheckedBridge(obfs4(it), answered = false) }

/** The second one is among the user's bridges already. */
private val found = ScanState(
    ScanPhase.DONE, SCANNED,
    results = silent.drop(80) + listOf(
        CheckedBridge(obfs4(11), true, 48), CheckedBridge(bridge(GOOD_BRIDGE), true, 71),
        CheckedBridge(webtunnel("files.example.com"), true, 154), CheckedBridge(webtunnel("example.org"), true, 1_203),
        CheckedBridge(vanilla(13), true, 62),
    ),
)

private val checkedBridges = listOf(
    CheckedBridge(obfs4(11), answered = true, millis = 48),
    CheckedBridge(obfs4(12), answered = false),
    CheckedBridge(webtunnel("files.example.com"), answered = false),
    CheckedBridge(
        bridge("snowflake 192.0.2.3:80 0123456789ABCDEF0123456789ABCDEF01234567 url=https://example.net/ fronts=example.com"),
        answered = true,
    ),
    CheckedBridge(vanilla(13), answered = true, millis = 62),
)
private val checked = ScanState(ScanPhase.DONE, checkedBridges.size, checkedBridges)

private val ownSettings =
    settings.copy(useOwnBridges = true, ownBridges = checkedBridges.joinToString("\n") { it.bridge.raw })

@Composable
private fun OwnBridges(
    settings: Settings,
    scan: ScanState = ScanState(),
    connection: ConnectionState = ConnectionState.Off,
) = OwnBridgesContent(
    settings.ownBridgeLines(), scan,
    CheckMemory().with(scan.results.associate { it.bridge to LastCheck(System.currentTimeMillis(), it.answered, it.millis) }),
    onCheck = { _, _ -> }, onStop = {}, connection, lockdown = false, needsReconnect = false, NoActions, settings, onChange = {}, onOpen = {}, onBack = {},
)

@Composable
private fun Scan(
    scan: ScanState,
    lists: KnownLists = KnownLists(),
    needsReconnect: Boolean = false,
    settings: Settings = io.github.center2055.onionhop.gallery.settings.copy(ownBridges = GOOD_BRIDGE),
) = ScanContent(
    scan, unwanted = setOf(obfs4(11), vanilla(13)), lists, onStart = { _, _ -> }, onStop = {}, onWant = { _, _ -> }, onRenewLists = {},
    needsReconnect, NoActions, settings, onChange = {}, onBack = {},
)

private fun scrollDown(rule: ComposeTestRule) {
    rule.onNode(hasScrollToIndexAction()).performSemanticsAction(SemanticsActions.ScrollBy) { it(0f, 10_000f) }
}

private fun ComposeTestRule.scrollTo(index: Int) {
    onNode(hasScrollToIndexAction()).performSemanticsAction(SemanticsActions.ScrollToIndex) { it(index) }
}

private fun chooseVanilla(rule: ComposeTestRule) {
    rule.scrollTo(1)
    rule.mainClock.advanceTimeByFrame()
    rule.onNode(hasTextInAnyFrame(R.string.transport_vanilla)).performSemanticsAction(SemanticsActions.OnClick)
}

private fun addDamagedBridge(rule: ComposeTestRule) {
    rule.scrollTo(inputIndex(1))
    rule.mainClock.advanceTimeByFrame()
    rule.onNode(hasSetTextAction())
        .performSemanticsAction(SemanticsActions.SetText) { it(AnnotatedString("obfs4 192.0.2.11 0123456789")) }
    rule.mainClock.advanceTimeByFrame()
    rule.onNode(hasTextInAnyFrame(R.string.own_bridges_add)).performSemanticsAction(SemanticsActions.OnClick)
}

/** The frames have languages of their own, whatever the phone is set to. */
private fun hasTextInAnyFrame(id: Int): SemanticsMatcher {
    val context = InstrumentationRegistry.getInstrumentation().targetContext
    return (Frame.All + Frame.Special + Frame.Narrow).map { it.locale }.distinct().map { locale ->
        val configuration = Configuration(context.resources.configuration).apply { setLocale(locale) }
        hasText(context.createConfigurationContext(configuration).getString(id))
    }.reduce(SemanticsMatcher::or)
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
