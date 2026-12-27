package io.github.center2055.onionhop.connect

import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.core.bridge.BridgeSelector
import io.github.center2055.onionhop.core.bridge.BridgeSources
import io.github.center2055.onionhop.core.bridge.FrontCheck
import io.github.center2055.onionhop.core.bridge.contactHosts
import io.github.center2055.onionhop.core.bridge.frontChecks
import io.github.center2055.onionhop.core.bridge.without
import io.github.center2055.onionhop.core.bridge.withoutFronts
import io.github.center2055.onionhop.core.smart.ReachabilityProbe
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.atomic.AtomicInteger
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.coroutineScope

/**
 * Finds out which bridges answer on this network and chooses the lines for the attempts from that. It contacts only
 * a few servers: each contact shows the phone and the bridge to the provider.
 */
internal class BridgeProbe(
    private val sources: BridgeSources,
    private val selector: BridgeSelector,
    private val servers: ServerCheck,
) : ReachabilityProbe {
    private val answered = ConcurrentHashMap<BridgeLine, Long>()
    private val silent: MutableSet<BridgeLine> = ConcurrentHashMap.newKeySet()
    private val deadFronts: MutableSet<String> = ConcurrentHashMap.newKeySet()
    private val used: MutableSet<BridgeLine> = ConcurrentHashMap.newKeySet()

    /** Whether no front has a certificate that is valid today. Then it is the clock of this phone that is wrong. */
    @Volatile
    var clockLooksWrong = false
        private set

    fun linesFor(transport: Transport): List<BridgeLine> {
        val probed = answered.entries.sortedBy { it.value }.map { it.key }.filter { it.transport == transport }
        // If nothing answered, the check itself may be blocked, and that says nothing about the bridges.
        val useless = if (probed.isEmpty()) emptySet() else silent
        val known = sources.copy(
            own = ownFor(transport),
            country = sources.country - useless,
            probed = probed,
            snapshot = sources.snapshot - useless,
        )
        return selector.forAttempt(transport, known, deadFronts).also { used += it }
    }

    /** The user's own bridges that were not in an attempt yet. Once all were, it starts over. */
    private fun ownFor(transport: Transport): List<BridgeLine> {
        val tried = used.map { it.host to it.port }.toSet()
        return sources.own.without(used).filter { it.transport == transport && (it.host to it.port) !in tried }
            .ifEmpty { sources.own }
    }

    /** Those of [lines] that differ from everything [linesFor] has returned. */
    fun unused(lines: List<BridgeLine>): List<BridgeLine> = lines.map { it.withoutFronts(deadFronts) }.without(used)

    /** Snowflake and meek lose a part of their tries to each dead front, so look for them before going that way. */
    suspend fun checkFronts(transport: Transport) {
        if (transport == Transport.SNOWFLAKE || transport == Transport.MEEK) countReachable(transport)
    }

    /** With more bridges than one attempt can use, asks a few of them first, so that dead ones do not waste it. */
    suspend fun checkLines(transport: Transport) {
        val lines = sources.own.ifEmpty { sources.country + sources.snapshot }
        if (BridgeSelector.attemptsForAll(transport, lines) > 1) countReachable(transport)
    }

    override suspend fun countReachable(transport: Transport): Int? = when (transport) {
        Transport.DIRECT -> null
        Transport.OBFS4, Transport.VANILLA -> countLines(transport) { servers.connects(it.host, it.port) }
        Transport.WEBTUNNEL -> countLines(transport, servers::acceptsWebtunnel)
        Transport.SNOWFLAKE, Transport.MEEK -> countFronts(selector.forProbe(transport, sources))
    }

    private suspend fun countLines(transport: Transport, check: suspend (BridgeLine) -> Long?): Int = coroutineScope {
        selector.forProbe(transport, sources).map { line ->
            async {
                val millis = check(line)
                if (millis != null) answered[line] = millis else silent += line
                millis != null
            }
        }.awaitAll().count { it }
    }

    private suspend fun countFronts(lines: List<BridgeLine>): Int = coroutineScope {
        val fronts = lines.flatMap(BridgeLine::frontChecks).distinctBy(FrontCheck::front).take(MAX_HOSTS)
        val hosts = lines.filter { it.frontChecks().isEmpty() }.flatMap(BridgeLine::contactHosts).distinct()
            .take(MAX_HOSTS - fronts.size)
        val wrongDates = AtomicInteger()
        val aliveFronts = fronts.map { check ->
            async { servers.forwards(check, wrongDates::incrementAndGet).also { if (!it) deadFronts += check.front } }
        }
        val aliveHosts = hosts.map { host -> async { servers.hasTls(host) } }
        (aliveFronts + aliveHosts).awaitAll().count { it }.also {
            // A single front may really have let its certificate expire.
            if (fronts.size > 1 && wrongDates.get() == fronts.size) clockLooksWrong = true
        }
    }

    private companion object {
        const val MAX_HOSTS = 6
    }
}
