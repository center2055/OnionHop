package io.github.center2055.onionhop.ui.home

import androidx.annotation.StringRes
import io.github.center2055.onionhop.AppScope
import io.github.center2055.onionhop.ConnectionState
import io.github.center2055.onionhop.ExitInfo
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.core.tor.BootstrapStage
import io.github.center2055.onionhop.core.update.LatestVersion
import io.github.center2055.onionhop.label
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.ui.bridge.bridgeChoice
import io.github.center2055.onionhop.ui.home.HomeText.Part
import io.github.center2055.onionhop.ui.home.HomeText.Words

/** What Home shows, still without a language, so that one test covers every state. */
internal data class HomeUi(
    val bulb: BulbLook,
    @StringRes val title: Int,
    val button: HomeButton,
    val rows: List<HomeRow>,
    val sentence: HomeText? = null,
    /** Shown after [sentence], but not read aloud with it, because it changes all the time. */
    val percent: Int? = null,
    /** Below the [sentence]. The last one says what happens to the traffic of the apps. */
    val notes: List<HomeText> = emptyList(),
    /** The local proxy listeners of a connection that has them. See [HomeProxy]. */
    val proxy: HomeProxy? = null,
    /** Beside a [button] that does something else: the only way out while the internet is blocked. */
    val offersDisconnect: Boolean = false,
    /** Changes with every new attempt; null if there is none. */
    val attempt: Int? = null,
    val connectedSince: Long? = null,
) {
    /** Those above the line with the bridge, if there is one. */
    val rowsAboveBridge: List<HomeRow>
        get() = if (rows.any { it is HomeRow.Bridge }) rows.takeWhile { it !is HomeRow.Bridge } else emptyList()
}

/**
 * Where a proxy client can reach the two local listeners of the current connection. [lanAddress] is the phone's
 * address in the local network, filled in by the screen only when [lan] is true and an address actually exists.
 */
internal data class HomeProxy(
    val socksPort: Int,
    val httpPort: Int,
    val lan: Boolean,
    val lanAddress: String? = null,
) {
    val socksHost: String get() = if (lan) lanAddress ?: LOOPBACK_HOST else LOOPBACK_HOST
    val httpHost: String get() = socksHost
    val isLanAddressMissing: Boolean get() = lan && lanAddress == null

    companion object {
        const val LOOPBACK_HOST = "127.0.0.1"
    }
}

/** [strong]: pressing it is what most people want now. [clickLabel] is for TalkBack: "Double tap to connect to Tor". */
internal enum class HomeButton(@StringRes val label: Int, @StringRes val clickLabel: Int, val strong: Boolean) {
    CONNECT(R.string.home_connect, R.string.home_connect_action, true),
    CONTINUE(R.string.home_continue, R.string.home_continue_action, true),
    TRY_AGAIN(R.string.home_try_again, R.string.home_connect_action, true),
    CANCEL(R.string.home_cancel, R.string.home_cancel_action, false),
    DISCONNECT(R.string.home_disconnect, R.string.home_disconnect_action, false),
    DISCONNECTING(R.string.home_disconnect, R.string.home_disconnect_action, false),
}

internal sealed interface HomeRow {
    data object Route : HomeRow

    /** What the user has chosen; null is any country. [lookingUp]: connected, but the address is not known yet. */
    data class ExitChoice(val country: String?, val lookingUp: Boolean = false) : HomeRow

    /** What websites see. */
    data class Exit(val exit: ExitInfo) : HomeRow

    /** [needsReconnect]: the user has chosen another way by now, but the connection does not use it yet. */
    data class Bridge(val value: HomeText, val needsReconnect: Boolean = false) : HomeRow

    /** [allApps]: the browser surely goes through Tor. */
    data class BrowserCheck(val allApps: Boolean) : HomeRow

    /** A button in Android's Quick Settings, offered after the first connection until the user has answered. */
    data object TileOffer : HomeRow

    /** Android may stop the connection in the background; the tap opens the phone's setting for that. */
    data object Background : HomeRow

    data class NewVersion(val version: LatestVersion) : HomeRow
    data class Step(val step: NextStep) : HomeRow
}

/** [scope]: the apps that go through Tor. With [lockdown] Android blocks the internet of everything outside the VPN. */
internal fun homeUi(
    state: ConnectionState,
    settings: Settings,
    scope: AppScope,
    lockdown: Boolean,
    needsReconnect: Boolean = false,
): HomeUi {
    val bulb = bulbLook(state)
    val choices = listOf(HomeRow.Bridge(Words(settings.bridgeChoice.title)), HomeRow.ExitChoice(settings.exitCountry))
    return when (state) {
        ConnectionState.Off -> HomeUi(
            bulb, R.string.home_off, HomeButton.CONNECT, choices, Words(R.string.home_off_sentence),
            notes = listOfNotNull(Words(R.string.home_lockdown).takeIf { lockdown }),
        )
        ConnectionState.NeedsPermission -> HomeUi(
            bulb, R.string.home_permission, HomeButton.CONTINUE, choices, Words(R.string.home_permission_sentence),
        )
        is ConnectionState.Preparing -> HomeUi(
            bulb, R.string.home_connecting, HomeButton.CANCEL, choices, Words(R.string.home_preparing),
            notes = listOf(meanwhile(state.holdsTraffic, scope, lockdown)),
        )
        is ConnectionState.Connecting -> HomeUi(
            bulb, R.string.home_connecting, HomeButton.CANCEL,
            rows = listOf(HomeRow.Bridge(attempt(state), needsReconnect), HomeRow.ExitChoice(settings.exitCountry)),
            sentence = step(state.bootstrap.percent, state.transport),
            percent = state.bootstrap.percent,
            notes = listOfNotNull(lastFailure(state), meanwhile(state.holdsTraffic, scope, lockdown)),
            attempt = state.attempt,
        )
        is ConnectionState.Checking -> HomeUi(
            bulb, R.string.home_checking, HomeButton.CANCEL,
            rows = listOf(HomeRow.Bridge(name(state.transport), needsReconnect), HomeRow.ExitChoice(settings.exitCountry)),
            sentence = Words(R.string.home_checking_sentence),
            notes = listOf(meanwhile(state.holdsTraffic, scope, lockdown)),
        )
        // No word about how long it has been connected: that would sound as if all was well.
        is ConnectionState.Connected if state.namesBlocked -> HomeUi(
            bulb, R.string.home_private_dns, HomeButton.DISCONNECT,
            rows = listOf(
                HomeRow.Step(NextStep.PRIVATE_DNS),
                HomeRow.Bridge(name(state.transport), needsReconnect),
                state.exit?.let(HomeRow::Exit) ?: HomeRow.ExitChoice(settings.exitCountry, lookingUp = true),
            ),
            sentence = Words(
                if (state.scope.isEverything) R.string.home_private_dns_all else R.string.home_private_dns_some,
            ),
        )
        is ConnectionState.Connected -> HomeUi(
            bulb, R.string.home_connected, HomeButton.DISCONNECT,
            rows = listOfNotNull(
                HomeRow.Route,
                HomeRow.Bridge(name(state.transport), needsReconnect),
                state.exit?.let(HomeRow::Exit) ?: HomeRow.ExitChoice(settings.exitCountry, lookingUp = true),
                // A browser check only makes sense when apps are captured. Proxy-only leaves them on the normal path.
                HomeRow.BrowserCheck(allApps = state.scope.isEverything).takeIf { state.mode.usesVpn },
            ),
            // Proxy-only must not promise that apps go through Tor: only clients configured for the proxy do.
            sentence = if (state.mode.usesVpn) protectedApps(state.scope) else Words(R.string.home_connected_proxy),
            notes = listOfNotNull(
                Words(R.string.home_proxy_lan).takeIf { state.mode.usesProxy && state.proxyLan },
            ),
            proxy = HomeProxy(
                socksPort = state.proxySocksPort,
                httpPort = state.proxyHttpPort,
                lan = state.proxyLan,
            ).takeIf { state.mode.usesProxy },
            connectedSince = state.sinceElapsedRealtime,
        )
        is ConnectionState.Reconnecting -> HomeUi(
            bulb, R.string.home_reconnecting, HomeButton.DISCONNECT,
            rows = listOf(HomeRow.Bridge(reconnecting(state), needsReconnect), HomeRow.ExitChoice(settings.exitCountry)),
            sentence = Words(
                when {
                    !state.mode.usesVpn -> R.string.home_reconnecting_proxy
                    scope.isEverything -> R.string.home_reconnecting_all
                    else -> R.string.home_reconnecting_some
                },
            ),
            notes = if (state.mode.usesVpn) {
                listOf(Words(if (lockdown) R.string.home_lockdown else R.string.home_disconnect_releases))
            } else {
                emptyList()
            },
        )
        is ConnectionState.NoInternet -> HomeUi(
            bulb, R.string.home_no_internet,
            button = if (state.holdsTraffic) HomeButton.DISCONNECT else HomeButton.CANCEL,
            rows = listOf(HomeRow.Step(NextStep.CHECK_INTERNET)) + choices,
            sentence = Words(R.string.home_no_internet_sentence),
            notes = listOfNotNull(
                Words(R.string.home_no_internet_sign_in),
                blocked(scope, lockdown).takeIf { state.holdsTraffic },
            ),
        )
        is ConnectionState.Failed -> HomeUi(
            bulb, failureTitle(state.reason), failureButton(state.reason),
            rows = nextSteps(state, settings).map(HomeRow::Step).ifEmpty { choices },
            sentence = failureSentence(state),
            notes = listOfNotNull(
                failureCause(state),
                if (state.holdsTraffic) blocked(scope, lockdown) else Words(if (lockdown) R.string.home_lockdown else R.string.home_off_sentence),
            ),
            offersDisconnect = state.holdsTraffic,
        )
        ConnectionState.Disconnecting -> HomeUi(bulb, R.string.home_disconnecting, HomeButton.DISCONNECTING, choices)
    }
}

/**
 * Home while everything is well, which takes more room than the way there. Only for measuring: first without an exit,
 * as after connecting, then with a common one whose name is long in many languages.
 */
internal fun usualUi(settings: Settings, scope: AppScope): List<HomeUi> =
    listOf(null, ExitInfo("0.0.0.0", settings.exitCountry ?: "us")).map { exit ->
        // This moment never comes, so it always says that the connection is new.
        val state = ConnectionState.Connected(Long.MAX_VALUE, Transport.DIRECT, exit, scope)
        homeUi(state, settings, scope, lockdown = false)
    }

private fun name(transport: Transport): HomeText = Words(transport.label)

private fun step(percent: Int, transport: Transport): HomeText = when (BootstrapStage.of(percent)) {
    BootstrapStage.STARTING, BootstrapStage.STARTING_BRIDGE_PROGRAM ->
        if (transport.isPluggable) Words(R.string.home_step_starting, Part.Way(transport))
        else Words(R.string.home_step_starting_tor)
    BootstrapStage.CONNECTING_TO_PROXY, BootstrapStage.CONNECTING -> Words(R.string.home_step_looking)
    BootstrapStage.REACHED, BootstrapStage.HANDSHAKE -> Words(R.string.home_step_found)
    BootstrapStage.SECURE_CONNECTION, BootstrapStage.LOADING_NETWORK_LIST -> Words(R.string.home_step_network)
    BootstrapStage.LOADING_RELAYS -> Words(R.string.home_step_relays)
    BootstrapStage.BUILDING_CIRCUITS, BootstrapStage.DONE -> Words(R.string.home_step_route)
}

private fun attempt(state: ConnectionState.Connecting): HomeText =
    if (state.attempts <= 1) {
        name(state.transport)
    } else {
        Words(
            R.string.home_attempt,
            Part.Way(state.transport), Part.Number(state.attempt), Part.Number(state.attempts),
        )
    }

private fun reconnecting(state: ConnectionState.Reconnecting): HomeText {
    val percent = state.bootstrap?.percent ?: return name(state.transport)
    return Words(R.string.home_progress, Part.Way(state.transport), Part.Percent(percent))
}

private fun lastFailure(state: ConnectionState.Connecting): HomeText? = state.lastFailure?.let {
    Words(
        R.string.home_attempt_stopped,
        Part.Way(it.transport), Part.Percent(it.percent), Part.Way(state.transport),
    )
}

private val AppScope.isEverything: Boolean get() = this == AppScope.All || this == AppScope.Except(0)

private fun protectedApps(scope: AppScope): HomeText = when {
    scope is AppScope.Only -> HomeText.Count(R.plurals.home_connected_only, scope.count)
    scope is AppScope.Except && scope.count > 0 -> HomeText.Count(R.plurals.home_connected_except, scope.count)
    else -> Words(R.string.home_connected_all)
}

/** What the apps can do until Tor is ready. */
private fun meanwhile(holdsTraffic: Boolean, scope: AppScope, lockdown: Boolean): HomeText = Words(
    when {
        lockdown || holdsTraffic && scope.isEverything -> R.string.home_meanwhile_blocked_all
        holdsTraffic -> R.string.home_meanwhile_blocked_some
        else -> R.string.home_meanwhile_normal
    },
)

private fun blocked(scope: AppScope, lockdown: Boolean): HomeText = Words(
    when {
        lockdown -> R.string.home_lockdown
        scope.isEverything -> R.string.home_blocked_all
        else -> R.string.home_blocked_some
    },
)
