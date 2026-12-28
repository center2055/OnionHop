package io.github.center2055.onionhop.connect

import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.core.bridge.contactHosts
import io.github.center2055.onionhop.core.bridge.frontChecks
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.flow
import kotlinx.coroutines.launch

/** [millis] is null if there was no answer, and for bridges that are only reached through large websites. */
internal data class CheckedBridge(val bridge: BridgeLine, val answered: Boolean, val millis: Long? = null)

/** Asks bridges whether they answer on this network, a few at a time. */
internal class BridgeScan(private val servers: ServerCheck) {
    /**
     * Asks the [bridges] in their order and ends as soon as [enough] have answered. Each contact shows the phone and
     * the bridge to the provider, so there are never more contacts open than answers missing. Whoever stops collecting
     * also ends the contacts.
     */
    fun check(bridges: List<BridgeLine>, enough: Int = Int.MAX_VALUE): Flow<CheckedBridge> = flow {
        coroutineScope {
            val waiting = bridges.iterator()
            val results = Channel<CheckedBridge>(Channel.UNLIMITED)
            var open = 0
            var missing = enough
            while (true) {
                while (waiting.hasNext() && open < minOf(MAX_AT_ONCE, missing)) {
                    val bridge = waiting.next()
                    open++
                    launch { results.send(ask(bridge)) }
                }
                if (open == 0) break
                val result = results.receive()
                open--
                if (result.answered) missing--
                emit(result)
            }
        }
    }

    private suspend fun ask(bridge: BridgeLine): CheckedBridge = when (bridge.transport) {
        Transport.OBFS4, Transport.VANILLA, Transport.DIRECT -> bridge.after(servers.connects(bridge.host, bridge.port))
        Transport.WEBTUNNEL -> bridge.after(servers.acceptsWebtunnel(bridge))
        Transport.SNOWFLAKE, Transport.MEEK -> CheckedBridge(bridge, answered = hasLivingFront(bridge))
    }

    private fun BridgeLine.after(millis: Long?) = CheckedBridge(this, answered = millis != null, millis)

    /** One is enough. How fast it is says nothing about the bridge behind it. */
    private suspend fun hasLivingFront(bridge: BridgeLine): Boolean {
        val fronts = bridge.frontChecks().take(MAX_FRONTS)
        if (fronts.isEmpty()) return bridge.contactHosts().take(MAX_FRONTS).any { servers.hasTls(it) }
        return fronts.any { servers.forwards(it, onWrongDate = {}) }
    }

    private companion object {
        const val MAX_AT_ONCE = 8
        const val MAX_FRONTS = 6
    }
}
