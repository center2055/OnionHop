package io.github.center2055.onionhop.core.bridge

import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.core.Transport
import kotlin.random.Random

/** Where lines can come from. All of them may hold several transports. */
data class BridgeSources(
    /** Bridges the user entered. If there are any, nothing else is used. */
    val own: List<BridgeLine> = emptyList(),
    /** Lines Tor recommends for the user's country. */
    val country: List<BridgeLine> = emptyList(),
    /** Lines that answered a probe on this network, fastest first. */
    val probed: List<BridgeLine> = emptyList(),
    /** Everything else: the built-in lines and the last known bridge lists. */
    val snapshot: List<BridgeLine> = emptyList(),
)

class BridgeSelector(private val random: Random) {
    /** Lines for one connection attempt, best first. Empty if there are none for this [transport]. */
    fun forAttempt(transport: Transport, sources: BridgeSources, deadFronts: Set<String> = emptySet()): List<BridgeLine> {
        val ranked = if (sources.own.isEmpty()) {
            sources.country + sources.probed + sources.snapshot.shuffled(random)
        } else {
            sources.probed.filter(sources.own::contains) + sources.own.shuffled(random)
        }
        return ranked.take(transport, MAX_LINES_PER_ATTEMPT).map { it.withoutFronts(deadFronts) }
    }

    /** Lines worth a probe before the attempt. */
    fun forProbe(transport: Transport, sources: BridgeSources): List<BridgeLine> {
        val ranked = sources.own.shuffled(random).ifEmpty { sources.country + sources.snapshot.shuffled(random) }
        return ranked.take(transport, MAX_LINES_PER_PROBE)
    }

    /**
     * The order in which a scan asks the [lines] for [transports]: a new one each time, so that all get their turn.
     * Those that do not hide Tor only get it when the others did not give enough answers.
     */
    fun forScan(transports: Set<Transport>, lines: List<BridgeLine>): List<BridgeLine> =
        lines.filter { it.transport in transports }.shuffled(random).sortedBy { !it.transport.isPluggable }.eachOnce()

    private fun List<BridgeLine>.take(transport: Transport, limit: Int): List<BridgeLine> =
        usable(transport).take(limit)

    companion object {
        /** Tor contacts all configured bridges at once, and each contact shows the phone and the bridge to the provider. */
        const val MAX_LINES_PER_ATTEMPT = 6
        const val MAX_LINES_PER_PROBE = 8

        /** How many attempts it takes until each of the [lines] for [transport] was tried. */
        fun attemptsForAll(transport: Transport, lines: List<BridgeLine>): Int =
            lines.usable(transport).chunked(MAX_LINES_PER_ATTEMPT).size

        private fun List<BridgeLine>.usable(transport: Transport): List<BridgeLine> =
            filter { it.transport == transport }.eachOnce()

        /** Of two bridges with the same address and port Tor silently keeps only the last, so the better one is chosen here. */
        private fun List<BridgeLine>.eachOnce(): List<BridgeLine> =
            distinctBy(::bridgeIdentity).distinctBy { it.host to it.port }
    }
}
