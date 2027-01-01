package io.github.center2055.onionhop.ui.home

import androidx.annotation.StringRes
import androidx.compose.material3.SnackbarHost
import androidx.compose.material3.SnackbarHostState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.platform.LocalResources
import androidx.compose.ui.res.stringResource
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.compose.LifecycleResumeEffect
import androidx.lifecycle.repeatOnLifecycle
import io.github.center2055.onionhop.ConnectionState
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.core.tor.NewIdentityLimit
import io.github.center2055.onionhop.look.appLook
import io.github.center2055.onionhop.settings.ChangeSettings
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.settings.isInstalled
import io.github.center2055.onionhop.settings.vpnOptions
import io.github.center2055.onionhop.tile.canOfferTile
import io.github.center2055.onionhop.tile.offerTile
import io.github.center2055.onionhop.ui.ConnectionActions
import io.github.center2055.onionhop.ui.Destination
import io.github.center2055.onionhop.ui.bridge.AskTorSheet
import io.github.center2055.onionhop.ui.bridge.BridgeChoice
import io.github.center2055.onionhop.ui.bridge.with
import io.github.center2055.onionhop.ui.components.rememberFirstTapOnly
import io.github.center2055.onionhop.ui.settings.askToRunInBackground
import io.github.center2055.onionhop.ui.settings.canAskToRunInBackground
import io.github.center2055.onionhop.ui.settings.mayRunInBackground
import io.github.center2055.onionhop.vpn.toScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

private enum class HomeSheet { FIRST_CONNECT, ASK_TOR, ROUTE }

private const val ROUTE_REFRESH_MILLIS = 5_000L

/**
 * With [lockdown] Android blocks the internet of everything outside the VPN, and with [needsReconnect] the connection
 * still uses another bridge than the settings say.
 */
@Composable
fun HomeScreen(
    connection: ConnectionState,
    lockdown: Boolean,
    needsReconnect: Boolean,
    actions: ConnectionActions,
    settings: Settings,
    onChange: ChangeSettings,
    onOpen: (Destination) -> Unit,
    notices: Notices = Notices(),
) {
    var sheet by rememberSaveable { mutableStateOf<HomeSheet?>(null) }
    var isChoosingCountry by rememberSaveable { mutableStateOf(false) }
    val context = LocalContext.current
    var runsInBackground by remember { mutableStateOf(context.mayRunInBackground()) }
    val canAskForBackground = remember(context) { context.canAskToRunInBackground() }
    LifecycleResumeEffect(context) {
        runsInBackground = context.mayRunInBackground()
        onPauseOrDispose {}
    }
    val scope = remember(settings.apps) { settings.vpnOptions(context.packageManager::isInstalled).apps.toScope() }
    val proxyConnection = (connection as? ConnectionState.Connected)?.takeIf { it.mode.usesProxy }
    val lanAddress by rememberLanIpv4(proxyConnection?.proxyLan == true)
    val proxyCircuits = currentProxyCircuits(connection)
    val circuitLine = if (proxyConnection != null && proxyCircuits.isNotEmpty()) {
        HomeText.Words(
            R.string.home_proxy_circuits,
            HomeText.Part.Number(proxyCircuits.size),
            HomeText.Part.Text(circuitNames(proxyCircuits)),
        )
    } else {
        null
    }
    val needsBackground = connection.hasLiveService() && !runsInBackground && canAskForBackground
    val notice = remember(connection, settings, notices, needsBackground) {
        // A hidden app has no tile: it would show our name.
        notices.first(
            settings,
            canOfferTile = canOfferTile() && !context.appLook().isHidden,
            needsBackground = needsBackground,
        )
    }
    val ui = remember(connection, settings, scope, lockdown, needsReconnect, notice, circuitLine, lanAddress) {
        var base = homeUi(connection, settings, scope, lockdown, needsReconnect).with(notice)
        val proxy = base.proxy
        if (proxy != null && proxy.lan) base = base.copy(proxy = proxy.copy(lanAddress = lanAddress))
        if (circuitLine != null) base = base.copy(notes = base.notes + circuitLine)
        base
    }
    val usual = remember(settings, scope, notice) { usualUi(settings, scope).map { it.with(notice) } }
    val route = currentRoute(connection, actions)
    val traffic = currentTraffic(isConnected = connection is ConnectionState.Connected, actions)
    StateHaptics(connection)

    val snackbar = remember { SnackbarHostState() }
    val coroutines = rememberCoroutineScope()
    val resources = LocalResources.current

    fun say(@StringRes text: Int) {
        coroutines.launch { snackbar.showSnackbar(resources.getString(text)) }
    }

    // Runs when the user comes back from the list of countries, because Home is not there meanwhile.
    LaunchedEffect(Unit) {
        if (isChoosingCountry) sheet = HomeSheet.FIRST_CONNECT
        isChoosingCountry = false
    }

    val connect = { if (settings.firstRunDone) actions.connect() else sheet = HomeSheet.FIRST_CONNECT }
    HomeContent(
        ui = ui,
        usual = usual,
        route = route,
        traffic = traffic,
        snackbar = snackbar,
        onButton = { button ->
            when (button) {
                HomeButton.CONNECT, HomeButton.CONTINUE, HomeButton.TRY_AGAIN -> connect()
                HomeButton.CANCEL, HomeButton.DISCONNECT -> actions.disconnect()
                HomeButton.DISCONNECTING -> Unit
            }
        },
        onDisconnect = actions::disconnect,
        onRow = { row ->
            when (row) {
                HomeRow.Route -> sheet = HomeSheet.ROUTE
                is HomeRow.Exit, is HomeRow.ExitChoice -> onOpen(Destination.EXIT)
                is HomeRow.Bridge -> onOpen(Destination.BRIDGE)
                is HomeRow.BrowserCheck -> if (!context.openTorCheck()) say(R.string.about_no_browser)
                HomeRow.TileOffer -> if (canOfferTile()) {
                    onChange { it.copy(tileOffered = true) }
                    offerTile(context, ::say)
                }
                HomeRow.Background -> context.askToRunInBackground()
                is HomeRow.NewVersion -> if (!context.openDownloads()) say(R.string.about_no_browser)
                is HomeRow.Step -> when (row.step) {
                    NextStep.CHECK_INTERNET -> context.openInternetSettings()
                    NextStep.LET_APP_CHOOSE -> {
                        onChange { it.with(BridgeChoice.AUTOMATIC) }
                        connect()
                    }
                    NextStep.OTHER_BRIDGE -> onOpen(Destination.BRIDGE)
                    NextStep.OTHER_OWN_BRIDGE -> onOpen(Destination.OWN_BRIDGES)
                    NextStep.ASK_TOR -> sheet = HomeSheet.ASK_TOR
                    NextStep.ADD_BRIDGES -> onOpen(Destination.OWN_BRIDGES)
                    NextStep.OTHER_EXIT -> onOpen(Destination.EXIT)
                    NextStep.SET_CLOCK -> context.openClockSettings()
                    NextStep.VPN_SETTINGS -> context.openVpnSettings()
                    NextStep.GET_APP_FILE -> if (!context.openDownloads()) say(R.string.about_no_browser)
                    NextStep.PRIVATE_DNS -> context.openNetworkSettings()
                    NextStep.OPEN_LOG -> onOpen(Destination.LOGS)
                }
            }
        },
        onDismiss = { row -> onChange { it.without(row) } },
    )

    var isRenewing by remember { mutableStateOf(false) }
    LaunchedEffect(isRenewing) {
        if (isRenewing) {
            delay(NewIdentityLimit.INTERVAL_MILLIS)
            isRenewing = false
        }
    }
    when (sheet) {
        HomeSheet.FIRST_CONNECT -> {
            val likelyCountry by produceState<String?>(null) { value = actions.likelyCountry() }
            FirstConnectSheet(
                country = settings.country ?: likelyCountry,
                settings = settings,
                onChooseCountry = {
                    sheet = null
                    isChoosingCountry = true
                    onOpen(Destination.COUNTRY)
                },
                onContinue = {
                    sheet = null
                    onChange { it.copy(firstRunDone = true) }
                    actions.connect()
                },
                onDismiss = { sheet = null },
            )
        }
        HomeSheet.ASK_TOR -> AskTorSheet(
            ask = actions::askForBridges,
            onConnect = {
                sheet = null
                onChange { it.with(BridgeChoice.AUTOMATIC) }
                actions.connect()
            },
            onDismiss = { sheet = null },
        )
        HomeSheet.ROUTE -> if (connection is ConnectionState.Connected) {
            RouteSheet(
                connection, route, traffic,
                canRenew = !isRenewing,
                onNewIdentity = {
                    isRenewing = true
                    actions.newIdentity()
                },
                onDismiss = { sheet = null },
            )
        } else {
            LaunchedEffect(Unit) { sheet = null }
        }
        null -> Unit
    }
}

@Composable
internal fun HomeContent(
    ui: HomeUi,
    usual: List<HomeUi>,
    route: List<RouteStep>,
    onButton: (HomeButton) -> Unit,
    onDisconnect: () -> Unit,
    onRow: (HomeRow) -> Unit,
    onDismiss: (HomeRow) -> Unit = {},
    traffic: () -> TrafficNow = { TrafficNow() },
    snackbar: SnackbarHostState = remember { SnackbarHostState() },
) {
    val haptics = LocalHapticFeedback.current
    val firstTapOnly = rememberFirstTapOnly()
    val coroutines = rememberCoroutineScope()
    val copied = stringResource(R.string.home_address_copied)
    HomeFrame(
        state = ui.title,
        button = { modifier ->
            OnionButton(
                ui.button, ui.bulb,
                onClick = {
                    firstTapOnly {
                        haptics.performHapticFeedback(HapticFeedbackType.ContextClick)
                        onButton(ui.button)
                    }
                },
                modifier,
            )
        },
        shown = HomeParts(
            status = { isRoomy ->
                HomeStatus(ui, traffic, isRoomy, onDisconnect) {
                    coroutines.launch { snackbar.showSnackbar(copied) }
                }
            },
            rows = { HomeRows(ui.rows, route, onRow, onDismiss) },
            aboveBridge = { HomeRows(ui.rowsAboveBridge, route, onRow, onDismiss) },
        ),
        // The numbers and the route change all the time, and what is usual must not.
        usual = HomeParts(
            status = { isRoomy -> usual.forEach { HomeStatus(it, { TrafficNow() }, isRoomy, onDisconnect) } },
            rows = { usual.forEach { HomeRows(it.rows, emptyList(), onRow, onDismiss) } },
            aboveBridge = { usual.forEach { HomeRows(it.rowsAboveBridge, emptyList(), onRow, onDismiss) } },
        ),
        snackbar = { SnackbarHost(snackbar, it) },
    )
}

/** Asks again and again while somebody is looking, because the route can change while the state stays the same. */
@Composable
private fun currentRoute(connection: ConnectionState, actions: ConnectionActions): List<RouteStep> {
    val connected = connection as? ConnectionState.Connected
    val lifecycle = LocalLifecycleOwner.current.lifecycle
    val route by produceState(emptyList<RouteStep>(), connected?.transport, connected?.exit) {
        if (connected == null) {
            value = emptyList()
            return@produceState
        }
        lifecycle.repeatOnLifecycle(Lifecycle.State.STARTED) {
            while (true) {
                value = routeSteps(actions.route(), connected.transport)
                delay(ROUTE_REFRESH_MILLIS)
            }
        }
    }
    return route
}

/**
 * Collects the proxy circuit monitor while Home is visible and the connection is up. The flow owns its read-only
 * control connection; leaving Home or losing the connection cancels it. Tor keeps the CIRC_BW counters between
 * subscriptions, so the displayed bytes of an active circuit do not restart when the screen is opened again.
 */
@Composable
private fun currentProxyCircuits(connection: ConnectionState): List<ProxyCircuit> {
    val context = LocalContext.current
    val connected = connection is ConnectionState.Connected && connection.mode.usesProxy
    val lifecycle = LocalLifecycleOwner.current.lifecycle
    val circuits by produceState(emptyList<ProxyCircuit>(), connected) {
        if (!connected) {
            value = emptyList()
            return@produceState
        }
        lifecycle.repeatOnLifecycle(Lifecycle.State.STARTED) {
            proxyCircuitFlow(context.applicationContext).collect { value = it }
        }
    }
    return circuits
}

/**
 * Formats the grouped circuit rows for the Home note. Each row is "username — size"; all circuits without a
 * SOCKS_USERNAME (the shared, unauthenticated ones) use the translated "without a name" label and appear once with
 * their summed size. Sizes reuse the app's existing KB/MB/GB formatting so every language keeps its units.
 */
@Composable
private fun circuitNames(circuits: List<ProxyCircuit>): String {
    val unnamed = stringResource(R.string.home_proxy_unnamed)
    val rows = groupProxyCircuits(circuits).map { group ->
        val name = group.username ?: unnamed
        "$name — ${dataSizeText(group.bytes)}"
    }
    return rows.joinToString(", ")
}

/** The phone says when connecting has worked or failed, as long as Home is open. */
@Composable
private fun StateHaptics(connection: ConnectionState) {
    val haptics = LocalHapticFeedback.current
    val news = when (connection) {
        is ConnectionState.Connected if connection.namesBlocked -> HapticFeedbackType.Reject
        is ConnectionState.Connected -> HapticFeedbackType.Confirm
        is ConnectionState.Failed -> HapticFeedbackType.Reject
        else -> null
    }
    var last by remember { mutableStateOf(news) }
    LaunchedEffect(news) {
        if (news != null && news != last) haptics.performHapticFeedback(news)
        last = news
    }
}
