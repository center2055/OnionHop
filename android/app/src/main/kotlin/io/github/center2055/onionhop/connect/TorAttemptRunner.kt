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
import io.github.center2055.onionhop.net.SocksPort
import io.github.center2055.onionhop.net.TorHttp
import kotlinx.coroutines.CoroutineStart
import kotlinx.coroutines.cancelChildren
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.channelFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.filterIsInstance
import kotlinx.coroutines.launch

/** Runs the attempts of one connect with the Tor program. */
internal class TorAttemptRunner(
    private val engine: TorEngine,
    private val port: SocksPort,
    private val exitCountry: String?,
    private val proxyEnabled: Boolean,
    private val proxyAllowLan: Boolean,
    private val traffic: TrafficMeter,
    private val proxySocksPort: Int,
    private val proxyHttpPort: Int,
    private val log: (String) -> Unit,
) : AttemptRunner {
    val socksPort: Int get() = port.number.value
    var session: TorSession? = null
        private set

    override fun start(attempt: Attempt): Flow<Bootstrap> = channelFlow {
        val tor = try {
            startOnFreePort(attempt)
        } catch (e: Exception) {
            currentCoroutineContext().ensureActive()
            log("Tor did not start: ${(e as? TorStartException)?.message ?: e.javaClass.simpleName}")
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
                port.release()
                return engine.start(
                    attempt, socksPort, exitCountry, proxyEnabled = proxyEnabled, proxyAllowLan = proxyAllowLan,
                    proxySocksPort = proxySocksPort, proxyHttpPort = proxyHttpPort,
                )
            } catch (e: TorStartException.PortInUse) {
                // Only the tunnel's random internal port is worth changing. A fixed public proxy port
                // being taken cannot be fixed by another internal port; the caller reports that port instead.
                if (e.port != socksPort) throw e
                port.guard(reservedPublicPorts())
            }
        }
        port.release()
        return engine.start(
            attempt, socksPort, exitCountry, proxyEnabled = proxyEnabled, proxyAllowLan = proxyAllowLan,
            proxySocksPort = proxySocksPort, proxyHttpPort = proxyHttpPort,
        )
    }

    override suspend fun measureTraffic(): TrafficResult = traffic.measure(socksPort)

    override suspend fun lacksExit(): Boolean = exitCountry != null && !engine.hasExitIn(exitCountry)

    override suspend fun stop() {
        session?.stop()
        session = null
        port.guard(reservedPublicPorts())
    }

    private fun reservedPublicPorts(): Set<Int> =
        if (proxyEnabled) setOf(proxySocksPort, proxyHttpPort) else emptySet()

    private companion object {
        const val CLOCK_SKEW = "CLOCK_SKEW"
        const val MAX_PORT_CHANGES = 2
    }
}

/** Tries whether websites load through the Tor on a port. */
internal fun interface TrafficMeter {
    suspend fun measure(socksPort: Int): TrafficResult
}

internal suspend fun measureTraffic(socksPort: Int): TrafficResult {
    val http = TorHttp(socksPort)
    return checkTraffic { url -> http.get(url) { true } }
}
