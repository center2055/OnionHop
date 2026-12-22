package io.github.center2055.onionhop.connect

import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.core.bridge.BridgeSelector
import io.github.center2055.onionhop.core.bridge.BridgeSources
import io.github.center2055.onionhop.core.bridge.FrontCheck
import io.github.center2055.onionhop.core.bridge.contactHosts
import io.github.center2055.onionhop.core.bridge.frontChecks
import io.github.center2055.onionhop.core.smart.ReachabilityProbe
import java.util.concurrent.ConcurrentHashMap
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
    private val servers: ServerCheck = ServerCheck(),
) : ReachabilityProbe {
    private val answered = ConcurrentHashMap<BridgeLine, Long>()
    private val silent: MutableSet<BridgeLine> = ConcurrentHashMap.newKeySet()
    private val deadFronts: MutableSet<String> = ConcurrentHashMap.newKeySet()

    fun linesFor(transport: Transport): List<BridgeLine> {
        val probed = answered.entries.sortedBy { it.value }.map { it.key }.filter { it.transport == transport }
        // If nothing answered, the check itself may be blocked, and that says nothing about the bridges.
        val country = if (probed.isEmpty()) sources.country else sources.country - silent
        return selector.forAttempt(transport, sources.copy(country = country, probed = probed), deadFronts)
    }

    override suspend fun countReachable(transport: Transport): Int? = when (transport) {
        Transport.DIRECT -> null
        Transport.OBFS4 -> countLines(transport) { servers.connects(it.host, it.port) }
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
        val aliveFronts = fronts.map { check ->
            async { servers.forwards(check).also { if (!it) deadFronts += check.front } }
        }
        val aliveHosts = hosts.map { host -> async { servers.hasTls(host) } }
        (aliveFronts + aliveHosts).awaitAll().count { it }
    }

    private companion object {
        const val MAX_HOSTS = 6
    }
}
