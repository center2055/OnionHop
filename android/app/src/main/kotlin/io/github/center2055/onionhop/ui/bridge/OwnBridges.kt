package io.github.center2055.onionhop.ui.bridge

import androidx.annotation.StringRes
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.core.bridge.BridgeCheck
import io.github.center2055.onionhop.core.bridge.BridgeProblem
import io.github.center2055.onionhop.core.bridge.PastedLine
import io.github.center2055.onionhop.core.bridge.checkPastedText
import io.github.center2055.onionhop.core.bridge.readBridgeList
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.settings.ownBridgeLines
import java.net.URI
import java.net.URISyntaxException

/** Adds the usable lines of [text] behind the others. Whoever adds bridges wants to use them, so all are turned on. */
internal fun Settings.withAddedBridges(text: String): Settings {
    val before = ownBridgeLines()
    val after = readBridgeList("$ownBridges\n$text")
    return if (after.size == before.size) this else withOwnBridges(after).copy(useOwnBridges = true, chosenBridge = null)
}

/** Uses only [bridge] from now on, or with null all of them. */
internal fun Settings.withChosenBridge(bridge: BridgeLine?): Settings = copy(useOwnBridges = true, chosenBridge = bridge?.raw)

/** Puts the usable lines of [text] in the place of [bridge]. If that was the chosen one, the first of them is now. */
internal fun Settings.withReplacedBridge(bridge: BridgeLine, text: String): Settings {
    val lines = readBridgeList(text)
    val chosen = if (chosenBridge == bridge.raw) lines.firstOrNull()?.raw else chosenBridge
    return copy(chosenBridge = chosen)
        .withOwnBridges(ownBridgeLines().flatMap { if (it == bridge) lines else listOf(it) })
}

internal fun Settings.withoutBridges(bridges: Collection<BridgeLine>): Settings =
    withOwnBridges(ownBridgeLines() - bridges.toSet())

/** Puts [deleted] back to where they were [before], but keeps what the user has added, changed or picked since. */
internal fun Settings.withRestoredBridges(before: Settings, deleted: Collection<BridgeLine>): Settings {
    val after = before.withoutBridges(deleted)
    val now = ownBridgeLines()
    val isUntouched =
        now == after.ownBridgeLines() && useOwnBridges == after.useOwnBridges && chosenBridge == after.chosenBridge

    val old = before.ownBridgeLines()
    val lines = now.toMutableList()
    for ((index, bridge) in old.withIndex()) {
        if (bridge !in deleted || bridge in lines) continue
        val above = old.take(index).lastOrNull { it in lines }
        lines.add(if (above == null) 0 else lines.indexOf(above) + 1, bridge)
    }
    return copy(
        // An empty list cannot be used, so nobody has turned that off.
        useOwnBridges = if (isUntouched || now.isEmpty()) before.useOwnBridges else useOwnBridges,
        chosenBridge = if (isUntouched) before.chosenBridge else chosenBridge,
    ).withOwnBridges(lines)
}

private fun Settings.withOwnBridges(bridges: List<BridgeLine>): Settings = copy(
    ownBridges = bridges.joinToString("\n") { it.raw },
    useOwnBridges = useOwnBridges && bridges.isNotEmpty(),
    chosenBridge = chosenBridge.takeIf { chosen -> bridges.any { it.raw == chosen } },
)

/** A line that cannot be used. [number] is its place in the text, counted from 1. */
internal data class RejectedLine(val number: Int, val text: String, val problem: BridgeProblem)

internal fun rejectedLines(text: String): List<RejectedLine> = checkPastedText(text).mapIndexedNotNull { index, line ->
    line.problem?.let { RejectedLine(index + 1, line.text, it) }
}

private val PastedLine.problem: BridgeProblem? get() = (check as? BridgeCheck.Invalid)?.problem

/**
 * Where a bridge is, for telling it apart from the others. The address in the lines of the other transports is a
 * placeholder; what counts there is the web address.
 */
internal val BridgeLine.place: String
    get() = when (transport) {
        Transport.WEBTUNNEL, Transport.SNOWFLAKE, Transport.MEEK -> args["url"]?.let(::hostOf)
        Transport.OBFS4, Transport.DIRECT -> null
    } ?: if (':' in host) "[$host]:$port" else "$host:$port"

private fun hostOf(url: String): String? = try {
    URI(url).host
} catch (_: URISyntaxException) {
    null
}

@get:StringRes
internal val BridgeProblem.reason: Int
    get() = when (this) {
        BridgeProblem.NOT_A_BRIDGE -> R.string.own_bridges_problem_not_a_bridge
        BridgeProblem.UNKNOWN_TRANSPORT -> R.string.own_bridges_problem_unknown
        BridgeProblem.PLAIN_BRIDGE -> R.string.own_bridges_problem_plain
        BridgeProblem.ADDRESS -> R.string.own_bridges_problem_address
        BridgeProblem.FINGERPRINT -> R.string.own_bridges_problem_fingerprint
        BridgeProblem.FORBIDDEN_CHARACTER -> R.string.own_bridges_problem_character
        BridgeProblem.ARGUMENT -> R.string.own_bridges_problem_argument
        BridgeProblem.CERT -> R.string.own_bridges_problem_cert
        BridgeProblem.URL -> R.string.own_bridges_problem_url
        BridgeProblem.RENDEZVOUS -> R.string.own_bridges_problem_rendezvous
        BridgeProblem.TOO_LONG -> R.string.own_bridges_problem_too_long
    }
