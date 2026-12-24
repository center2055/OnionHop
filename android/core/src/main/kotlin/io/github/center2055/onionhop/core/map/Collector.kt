package io.github.center2055.onionhop.core.map

import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.core.bridge.readBridgeList
import io.github.center2055.onionhop.core.bridge.spreadOut
import kotlin.random.Random

/** The public bridge lists of the OnionHop project, which are tested every day. */
object Collector {
    /** The transports it has lists for. The other ones have fixed servers. */
    val TRANSPORTS = listOf(Transport.OBFS4, Transport.WEBTUNNEL, Transport.VANILLA)

    private val MIRRORS = listOf(
        "https://raw.githubusercontent.com/center2055/OnionHop-Bridges-Collector/main/bridge/",
        "https://center2055.github.io/OnionHop-Bridges-Collector/bridge/",
    )

    /** Fewer lines than this mean that the collector has a problem. The list the app has is better then. */
    private const val MIN_LINES = 20

    /** Where the list for [transport] is, in the order to try. */
    fun urls(transport: Transport): List<String> = MIRRORS.map { "$it${transport.id}_tested.txt" }

    /** A random choice from a downloaded list, or null if the list is not worth using. */
    fun choose(text: String, transport: Transport, random: Random): List<BridgeLine>? =
        readBridgeList(text).filter { it.transport == transport }.spreadOut(random).takeIf { it.size >= MIN_LINES }
}
