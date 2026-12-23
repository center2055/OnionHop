package io.github.center2055.onionhop.connect

import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.engine.RouteHop
import io.github.center2055.onionhop.engine.TorSession as RunningTor
import io.github.center2055.onionhop.vpn.TorSession
import java.io.IOException
import kotlin.time.Duration
import kotlinx.coroutines.CoroutineStart
import kotlinx.coroutines.cancelChildren
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.selects.select
import kotlinx.coroutines.withTimeoutOrNull

/** A Tor that has passed the traffic check. [upkeep] is work that needs it. It must not fail. */
internal class CheckedTorSession(
    private val tor: RunningTor,
    override val transport: Transport,
    override val socksPort: Int,
    private val traffic: TrafficMeter,
    private val upkeep: suspend () -> Unit,
) : TorSession {
    /** The caller waits here for as long as the connection is in use, so this also runs the [upkeep]. */
    override suspend fun awaitEnd() = coroutineScope {
        val ended = launch { tor.awaitExit() }
        val broken = launch { awaitNoTraffic() }
        launch { upkeep() }
        select {
            ended.onJoin {}
            broken.onJoin {}
        }
        coroutineContext.cancelChildren()
    }

    /** Tor often loses its circuits for a moment and recovers, so only the traffic check decides. */
    private suspend fun awaitNoTraffic(): Unit = coroutineScope {
        val trouble = TorTrouble()
        // Listens all the time, because Tor says some things only once.
        launch(start = CoroutineStart.UNDISPATCHED) { tor.events.collect(trouble::onEvent) }
        while (true) {
            trouble.exists.first { it }
            val recovered = withTimeoutOrNull(RECOVERY_MILLIS) { trouble.exists.first { !it } } != null
            if (recovered) continue
            // Before the check, so that new trouble during the check counts.
            trouble.forget()
            if (!traffic.measure(socksPort).carriesTraffic) break
            delay(CHECK_PAUSE_MILLIS)
        }
        coroutineContext.cancelChildren()
    }

    override suspend fun countryOf(ip: String): String? = ifRunning { tor.countryOf(ip) }

    override suspend fun route(): List<RouteHop> = ifRunning { tor.route() }.orEmpty()

    override suspend fun circuitsTo(server: String): Set<String> = ifRunning { tor.circuitsTo(server) }.orEmpty()

    override suspend fun routeFrom(exit: String, circuits: Set<String>): List<RouteHop> =
        ifRunning { tor.routeFrom(exit, circuits) }.orEmpty()

    override suspend fun newIdentity(): Duration = ifRunning { tor.newIdentity() } ?: Duration.ZERO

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

        /** A bad network can look like trouble all day, and each check costs battery and data. */
        const val CHECK_PAUSE_MILLIS = 120_000L
    }
}
