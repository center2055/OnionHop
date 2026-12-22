package io.github.center2055.onionhop.connect

import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.engine.RouteHop
import io.github.center2055.onionhop.core.tor.TorEvent
import io.github.center2055.onionhop.engine.TorSession as RunningTor
import io.github.center2055.onionhop.vpn.TorSession
import java.io.IOException
import kotlinx.coroutines.cancelChildren
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.selects.select
import kotlinx.coroutines.withTimeoutOrNull

/** A Tor that has passed the traffic check. */
internal class CheckedTorSession(
    private val tor: RunningTor,
    override val transport: Transport,
    override val socksPort: Int,
) : TorSession {
    override suspend fun awaitEnd() = coroutineScope {
        val ended = launch { tor.awaitExit() }
        val broken = launch { awaitNoTraffic() }
        select {
            ended.onJoin {}
            broken.onJoin {}
        }
        coroutineContext.cancelChildren()
    }

    /** Tor often loses its circuits for a moment and recovers, so only the traffic check decides. */
    private suspend fun awaitNoTraffic() {
        do {
            tor.events.first { it is TorEvent.CircuitNotEstablished || it == TorEvent.NetworkLiveness(up = false) }
            val recovered = withTimeoutOrNull(RECOVERY_MILLIS) { tor.events.first { it is TorEvent.CircuitEstablished } }
        } while (recovered != null || measureTraffic(socksPort).carriesTraffic)
    }

    override suspend fun countryOf(ip: String): String? = ifRunning { tor.countryOf(ip) }

    override suspend fun route(): List<RouteHop> = ifRunning { tor.route() }.orEmpty()

    override suspend fun newIdentity() {
        ifRunning { tor.newIdentity() }
    }

    override suspend fun setExitCountry(countryCode: String?) {
        ifRunning { tor.setExitCountry(countryCode) }
    }

    override suspend fun stop() = tor.stop()

    /** If Tor has just ended, [awaitEnd] reports it. */
    private suspend fun <T> ifRunning(call: suspend () -> T): T? = try {
        call()
    } catch (_: IOException) {
        null
    }

    private companion object {
        const val RECOVERY_MILLIS = 20_000L
    }
}
