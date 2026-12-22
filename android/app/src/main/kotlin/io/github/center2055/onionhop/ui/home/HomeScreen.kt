package io.github.center2055.onionhop.ui.home

import android.os.SystemClock
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.repeatOnLifecycle
import io.github.center2055.onionhop.ConnectionState
import io.github.center2055.onionhop.core.tor.NewIdentityLimit
import io.github.center2055.onionhop.settings.ChangeSettings
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.ui.ConnectionActions
import io.github.center2055.onionhop.ui.Destination
import kotlinx.coroutines.delay

private enum class HomeSheet { FIRST_CONNECT, COUNTRY, ROUTE }

private const val ROUTE_REFRESH_MILLIS = 5_000L

/** The button changes its meaning at once, so the second half of a double tap would undo the first. */
private const val DOUBLE_TAP_MILLIS = 400L

@Composable
fun HomeScreen(
    connection: ConnectionState,
    actions: ConnectionActions,
    settings: Settings,
    onChange: ChangeSettings,
    onOpen: (Destination) -> Unit,
) {
    var sheet by rememberSaveable { mutableStateOf<HomeSheet?>(null) }
    val ui = remember(connection, settings) { homeUi(connection, settings) }
    val route = currentRoute(connection, actions)
    val context = LocalContext.current
    StateHaptics(connection)

    val connect = { if (settings.firstRunDone) actions.connect() else sheet = HomeSheet.FIRST_CONNECT }
    HomeContent(
        ui = ui,
        route = route,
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
                is HomeRow.BrowserCheck -> context.openTorCheck()
                is HomeRow.Step -> when (row.step) {
                    NextStep.CHECK_INTERNET -> context.openInternetSettings()
                    NextStep.LET_APP_CHOOSE -> {
                        onChange { it.copy(transport = null, useOwnBridges = false) }
                        connect()
                    }
                    NextStep.OTHER_BRIDGE -> onOpen(Destination.BRIDGE)
                    NextStep.ADD_BRIDGES -> onOpen(Destination.OWN_BRIDGES)
                    NextStep.SET_CLOCK -> context.openClockSettings()
                    NextStep.VPN_SETTINGS -> context.openVpnSettings()
                    NextStep.GET_APP_FILE -> context.openDownloads()
                    NextStep.OPEN_LOG -> onOpen(Destination.LOGS)
                }
            }
        },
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
                onChooseCountry = { sheet = HomeSheet.COUNTRY },
                onContinue = {
                    sheet = null
                    onChange { it.copy(firstRunDone = true) }
                    actions.connect()
                },
                onDismiss = { sheet = null },
            )
        }
        HomeSheet.COUNTRY -> CountrySheet(
            selected = settings.country,
            onSelect = { country ->
                onChange { it.copy(country = country) }
                sheet = HomeSheet.FIRST_CONNECT
            },
            onDismiss = { sheet = HomeSheet.FIRST_CONNECT },
        )
        HomeSheet.ROUTE -> if (connection is ConnectionState.Connected) {
            RouteSheet(
                connection, route,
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
    route: List<RouteStep>,
    onButton: (HomeButton) -> Unit,
    onDisconnect: () -> Unit,
    onRow: (HomeRow) -> Unit,
) {
    val haptics = LocalHapticFeedback.current
    var pressedAt by remember { mutableLongStateOf(0) }
    HomeFrame(
        bulb = { AnimatedBulb(ui.bulb, it) },
        status = {
            HomeStatus(
                ui,
                onButton = { button ->
                    val now = SystemClock.uptimeMillis()
                    if (now - pressedAt >= DOUBLE_TAP_MILLIS) {
                        pressedAt = now
                        haptics.performHapticFeedback(HapticFeedbackType.ContextClick)
                        onButton(button)
                    }
                },
                onDisconnect,
            )
        },
        rows = { HomeRows(ui.rows, route, onRow) },
    )
}

/** Asks Tor again and again while somebody is looking, because it changes the route without saying so. */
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

/** The phone says when connecting has worked or failed, as long as Home is open. */
@Composable
private fun StateHaptics(connection: ConnectionState) {
    val haptics = LocalHapticFeedback.current
    val news = when (connection) {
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
