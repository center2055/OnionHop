package io.github.center2055.onionhop.connect

import io.github.center2055.onionhop.core.Attempt
import io.github.center2055.onionhop.core.Bootstrap
import io.github.center2055.onionhop.core.smart.AttemptRunner
import io.github.center2055.onionhop.core.smart.TrafficResult
import io.github.center2055.onionhop.core.smart.checkTraffic
import io.github.center2055.onionhop.core.tor.TorEvent
import io.github.center2055.onionhop.engine.TorEngine
import io.github.center2055.onionhop.engine.TorSession
import io.github.center2055.onionhop.engine.TorStartException
import io.github.center2055.onionhop.net.TorHttp
import java.io.IOException
import java.net.InetAddress
import java.net.ServerSocket
import kotlinx.coroutines.CoroutineStart
import kotlinx.coroutines.cancelChildren
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.channelFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.filterIsInstance
import kotlinx.coroutines.launch

/** Runs the attempts of one connect with the Tor program. */
internal class TorAttemptRunner(
    private val engine: TorEngine,
    firstPort: Int,
    private val exitCountry: String?,
    private val log: (String) -> Unit,
) : AttemptRunner {
    var socksPort: Int = firstPort
        private set
    var session: TorSession? = null
        private set

    override fun start(attempt: Attempt): Flow<Bootstrap> = channelFlow {
        val tor = try {
            startOnFreePort(attempt)
        } catch (e: TorStartException) {
            log("Tor did not start: ${e.message}")
            throw e
        }
        session = tor
        val clockSkewed = MutableStateFlow(false)
        // At once, because Tor's events are not repeated for late listeners.
        launch(start = CoroutineStart.UNDISPATCHED) {
            tor.events.filterIsInstance<TorEvent.ClockSkew>().collect { clockSkewed.value = true }
        }
        launch {
            combine(tor.bootstrap, clockSkewed) { last, skewed -> if (skewed) last.copy(reason = CLOCK_SKEW) else last }
                .collect(::send)
        }
        tor.awaitExit()
        coroutineContext.cancelChildren()
    }

    private suspend fun startOnFreePort(attempt: Attempt): TorSession {
        repeat(MAX_PORT_CHANGES) {
            try {
                return engine.start(attempt, socksPort, exitCountry)
            } catch (_: TorStartException.PortInUse) {
                socksPort = freeLoopbackPort()
            }
        }
        return engine.start(attempt, socksPort, exitCountry)
    }

    override suspend fun measureTraffic(): TrafficResult = measureTraffic(socksPort)

    override suspend fun stop() {
        session?.stop()
        session = null
    }

    private companion object {
        const val CLOCK_SKEW = "CLOCK_SKEW"
        const val MAX_PORT_CHANGES = 2
    }
}

internal suspend fun measureTraffic(socksPort: Int): TrafficResult {
    val http = TorHttp(socksPort)
    return checkTraffic { url -> http.get(url) { true } }
}

@Throws(IOException::class)
fun freeLoopbackPort(): Int = ServerSocket(0, 1, InetAddress.getLoopbackAddress()).use { it.localPort }
