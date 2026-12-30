package io.github.center2055.onionhop.ui.home

import androidx.annotation.StringRes
import io.github.center2055.onionhop.ConnectionState.Failed
import io.github.center2055.onionhop.FailReason
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.core.tor.BootstrapStage
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.settings.leavesOutOwnBridges
import io.github.center2055.onionhop.ui.bridge.BridgeChoice
import io.github.center2055.onionhop.ui.bridge.bridgeChoice
import io.github.center2055.onionhop.ui.home.HomeText.Part
import io.github.center2055.onionhop.ui.home.HomeText.Words

/** What the user can do when something does not work, apart from trying again. */
internal enum class NextStep(@StringRes val title: Int, @StringRes val hint: Int) {
    CHECK_INTERNET(R.string.home_next_internet, R.string.home_next_internet_hint),
    LET_APP_CHOOSE(R.string.home_next_automatic, R.string.home_next_automatic_hint),
    OTHER_BRIDGE(R.string.home_next_bridge, R.string.home_next_bridge_hint),
    OTHER_OWN_BRIDGE(R.string.home_next_bridge, R.string.home_next_own_bridge_hint),
    ASK_TOR(R.string.home_next_ask_tor, R.string.home_next_ask_tor_hint),
    ADD_BRIDGES(R.string.home_next_add_bridges, R.string.home_next_add_bridges_hint),
    OTHER_EXIT(R.string.home_next_exit, R.string.home_next_exit_hint),
    SET_CLOCK(R.string.home_next_clock, R.string.home_next_clock_hint),
    VPN_SETTINGS(R.string.home_next_vpn, R.string.home_next_vpn_hint),
    GET_APP_FILE(R.string.home_next_app_file, R.string.home_next_app_file_hint),
    PRIVATE_DNS(R.string.home_next_network, R.string.home_private_dns_hint),
    OPEN_LOG(R.string.home_next_log, R.string.home_next_log_hint),
}

@StringRes
internal fun failureTitle(reason: FailReason): Int =
    if (reason == FailReason.VPN_TURNED_OFF) R.string.home_off else R.string.home_failed

internal fun failureButton(reason: FailReason): HomeButton =
    if (reason == FailReason.VPN_TURNED_OFF) HomeButton.CONNECT else HomeButton.TRY_AGAIN

internal fun failureSentence(failure: Failed): HomeText = when (failure.reason) {
    FailReason.NOTHING_GOT_THROUGH -> when {
        failure.attempts > 1 -> HomeText.Count(R.plurals.home_failed_ways, failure.attempts)
        failure.transport != null -> Words(R.string.home_failed_way, Part.Way(failure.transport))
        else -> Words(R.string.home_failed_nothing)
    }
    FailReason.TOR_STOPPED -> Words(R.string.home_failed_tor_stopped)
    FailReason.WRONG_CLOCK -> Words(R.string.home_failed_clock)
    FailReason.PERMISSION_DECLINED -> Words(R.string.home_failed_permission)
    FailReason.OTHER_VPN_ALWAYS_ON -> Words(R.string.home_failed_other_vpn)
    FailReason.VPN_TURNED_OFF -> Words(R.string.home_failed_turned_off)
    FailReason.WRONG_APP_FILE -> Words(R.string.home_failed_app_file, Part.Processor)
    FailReason.NO_BRIDGES -> Words(R.string.home_failed_no_bridges)
    FailReason.NO_EXIT -> Words(R.string.home_failed_no_exit)
    FailReason.PROXY_PORT_TAKEN -> failure.proxyPort?.let { port ->
        Words(R.string.home_failed_proxy_port, Part.Number(port))
    } ?: Words(R.string.home_failed_proxy_port_unknown)
    FailReason.INTERNAL -> Words(R.string.home_failed_internal)
}

/** How far the best attempt got tells what was in the way. */
internal fun failureCause(failure: Failed): HomeText? {
    if (failure.reason != FailReason.NOTHING_GOT_THROUGH) return null
    return when (BootstrapStage.of(failure.furthestPercent)) {
        BootstrapStage.STARTING -> Words(R.string.home_cause_no_answer)
        BootstrapStage.STARTING_BRIDGE_PROGRAM, BootstrapStage.CONNECTING_TO_PROXY ->
            Words(R.string.home_cause_not_started)
        BootstrapStage.CONNECTING -> Words(R.string.home_cause_not_reached)
        BootstrapStage.REACHED, BootstrapStage.HANDSHAKE -> Words(R.string.home_cause_cut)
        BootstrapStage.DONE -> Words(R.string.home_cause_no_websites)
        else -> Words(R.string.home_cause_slow, Part.Percent(failure.furthestPercent))
    }
}

/** At most three, the most promising one first. Empty if there is nothing better than to try again. */
internal fun nextSteps(failure: Failed, settings: Settings): List<NextStep> {
    val otherWay = if (settings.bridgeChoice == BridgeChoice.AUTOMATIC) NextStep.OTHER_BRIDGE else NextStep.LET_APP_CHOOSE
    return when (failure.reason) {
        FailReason.NOTHING_GOT_THROUGH -> listOf(
            when {
                failure.furthestPercent == 0 -> NextStep.CHECK_INTERNET
                settings.useOwnBridges && settings.leavesOutOwnBridges() -> NextStep.OTHER_OWN_BRIDGE
                else -> NextStep.ASK_TOR
            },
            otherWay,
            NextStep.OPEN_LOG,
        )
        FailReason.NO_BRIDGES -> listOf(NextStep.ADD_BRIDGES, otherWay, NextStep.OPEN_LOG)
        FailReason.NO_EXIT -> listOf(NextStep.OTHER_EXIT, NextStep.OPEN_LOG)
        FailReason.TOR_STOPPED -> listOf(otherWay, NextStep.OPEN_LOG)
        FailReason.WRONG_CLOCK -> listOf(NextStep.SET_CLOCK, NextStep.OPEN_LOG)
        FailReason.OTHER_VPN_ALWAYS_ON -> listOf(NextStep.VPN_SETTINGS)
        FailReason.WRONG_APP_FILE -> listOf(NextStep.GET_APP_FILE, NextStep.OPEN_LOG)
        FailReason.PROXY_PORT_TAKEN -> listOf(NextStep.OPEN_LOG)
        FailReason.INTERNAL -> listOf(NextStep.OPEN_LOG)
        FailReason.PERMISSION_DECLINED, FailReason.VPN_TURNED_OFF -> emptyList()
    }
}
