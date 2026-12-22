package io.github.center2055.onionhop.connect

import io.github.center2055.onionhop.AttemptFailure
import io.github.center2055.onionhop.FailReason
import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.core.bridge.BridgeSelector
import io.github.center2055.onionhop.core.bridge.BridgeSources
import io.github.center2055.onionhop.core.map.CountryBridges
import io.github.center2055.onionhop.core.smart.Ladder
import io.github.center2055.onionhop.core.smart.NetworkMemoryStore
import io.github.center2055.onionhop.core.smart.SmartConnectEvent
import io.github.center2055.onionhop.core.smart.SmartConnectResult
import io.github.center2055.onionhop.core.smart.SmartConnectRunner
import io.github.center2055.onionhop.core.smart.chooseCountry
import io.github.center2055.onionhop.engine.TorEngine
import io.github.center2055.onionhop.engine.TorStartException
import io.github.center2055.onionhop.net.NetworkMonitor
import io.github.center2055.onionhop.net.NetworkStatus
import io.github.center2055.onionhop.vpn.ConnectOutcome
import io.github.center2055.onionhop.vpn.ConnectProgress
import io.github.center2055.onionhop.vpn.ConnectRequest
import io.github.center2055.onionhop.vpn.Connector
import kotlin.random.Random
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock

/** The user's settings for the way into Tor. Everything empty means that Smart Connect decides. */
data class ConnectChoices(
    val country: String? = null,
    val transport: Transport? = null,
    val ownBridges: List<BridgeLine> = emptyList(),
)

/** Smart Connect with the parts of this phone: where it is, what is reachable, and the Tor program. */
internal class SmartConnector(
    private val engine: TorEngine,
    private val phone: Phone,
    private val networks: NetworkMonitor,
    private val memory: NetworkMemoryStore,
    private val bundled: suspend () -> BundledBridges,
    private val choices: suspend () -> ConnectChoices,
    private val log: (String) -> Unit,
) : Connector {
    private val connecting = Mutex()
    private var torRuns = false

    override suspend fun connect(request: ConnectRequest, onProgress: (ConnectProgress) -> Unit): ConnectOutcome =
        connecting.withLock {
            if (!canRunTor()) return ConnectOutcome.Failed(FailReason.WRONG_APP_FILE)
            val choices = choices()
            val bundled = bundled()
            val country = findCountry(choices)
            val advice = country?.let { bundled.map?.get(it) }
            val ladder = ladder(choices, country, advice)
            val probe = BridgeProbe(
                BridgeSources(choices.ownBridges, country = advice?.lines.orEmpty(), snapshot = bundled.lines),
                BridgeSelector(Random.Default),
            )
            val attempts = TorAttemptRunner(engine, request.socksPort, request.exitCountry, log)
            val runner = SmartConnectRunner(attempts, probe, probe::linesFor, memory, ::isOnline)
            val report = ProgressReport(onProgress, log)

            val lastWay = request.tryFirst?.takeIf { it in ladder.transports }?.let { Ladder.of(listOf(it)) }
            var result = lastWay?.let { runner.connectOnline(it, country, report) }
            if (result !is SmartConnectResult.Connected) result = runner.connectOnline(ladder, country, report)
            outcome(result, attempts)
        }

    private suspend fun canRunTor(): Boolean {
        if (torRuns) return true
        try {
            log(engine.checkBinary())
            torRuns = true
        } catch (e: TorStartException) {
            log(e.message.orEmpty())
        }
        return torRuns
    }

    private suspend fun findCountry(choices: ConnectChoices): String? {
        val now = System.currentTimeMillis()
        val signals = phone.countrySignals(choices.country, memory.read().country(now))
        memory.update { it.withCountry(signals.reliable, now) }
        val choice = chooseCountry(signals)
        log("Smart Connect plans for ${choice?.let { "${it.code} (${it.source})" } ?: "an unknown country"}")
        return choice?.code
    }

    private fun ladder(choices: ConnectChoices, country: String?, advice: CountryBridges?): Ladder = when {
        choices.ownBridges.isNotEmpty() -> Ladder.of(choices.ownBridges.map { it.transport }.distinct())
        choices.transport != null -> Ladder.of(listOf(choices.transport))
        else -> Ladder.forCountry(country, advice?.transports.orEmpty())
    }

    /** The caller cancels this when the phone really is offline; a gap of a moment is waited out. */
    private suspend fun SmartConnectRunner.connectOnline(
        ladder: Ladder,
        country: String?,
        report: ProgressReport,
    ): SmartConnectResult {
        while (true) {
            networks.status.first { it is NetworkStatus.Online }
            val result = connect(ladder, phone.networkKey(country), report::onEvent)
            if (result != SmartConnectResult.NoInternet) return result
        }
    }

    private fun isOnline() = networks.status.value is NetworkStatus.Online

    private fun outcome(result: SmartConnectResult, attempts: TorAttemptRunner): ConnectOutcome = when (result) {
        is SmartConnectResult.Connected -> ConnectOutcome.Ready(
            CheckedTorSession(checkNotNull(attempts.session), result.transport, attempts.socksPort),
        )
        is SmartConnectResult.Failed -> ConnectOutcome.Failed(
            reason = when (result.reason) {
                SmartConnectResult.Reason.NOTHING_GOT_THROUGH -> FailReason.NOTHING_GOT_THROUGH
                SmartConnectResult.Reason.TOR_STOPPED -> FailReason.TOR_STOPPED
                SmartConnectResult.Reason.WRONG_CLOCK -> FailReason.WRONG_CLOCK
            },
            furthestPercent = result.furthestPercent,
            transport = result.transport,
            attempts = result.attempts,
        )
        SmartConnectResult.NoBridges -> ConnectOutcome.Failed(FailReason.NO_BRIDGES)
        SmartConnectResult.NoInternet -> error("connectOnline waits for a network")
    }
}

/** Turns Smart Connect's events into what the screen shows. */
private class ProgressReport(private val onProgress: (ConnectProgress) -> Unit, private val log: (String) -> Unit) {
    private var lastFailure: AttemptFailure? = null

    fun onEvent(event: SmartConnectEvent) {
        when (event) {
            is SmartConnectEvent.Connecting -> onProgress(
                ConnectProgress.Attempting(event.transport, event.number, event.total, event.bootstrap, lastFailure),
            )
            is SmartConnectEvent.CheckingTraffic -> onProgress(ConnectProgress.Checking(event.transport))
            is SmartConnectEvent.AttemptFailed -> {
                lastFailure = AttemptFailure(event.transport, event.last.percent)
                log("${event.transport} failed at ${event.last.percent} % after ${event.after}: ${event.cause}")
            }
            is SmartConnectEvent.Planned -> log("Plan: ${event.transports.joinToString()}")
            is SmartConnectEvent.ReachabilityChecked -> log("Reachable: ${event.reachable}")
            SmartConnectEvent.CheckingReachability -> Unit
        }
    }
}
