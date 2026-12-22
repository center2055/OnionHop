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
import io.github.center2055.onionhop.core.smart.SmartConnectResult.Failed
import io.github.center2055.onionhop.core.smart.SmartConnectResult.Reason
import io.github.center2055.onionhop.core.smart.SmartConnectRunner
import io.github.center2055.onionhop.engine.TorEngine
import io.github.center2055.onionhop.engine.TorStartException
import io.github.center2055.onionhop.net.NetworkMonitor
import io.github.center2055.onionhop.net.NetworkStatus
import io.github.center2055.onionhop.net.TorHttp
import io.github.center2055.onionhop.vpn.ConnectOutcome
import io.github.center2055.onionhop.vpn.ConnectProgress
import io.github.center2055.onionhop.vpn.ConnectRequest
import io.github.center2055.onionhop.vpn.Connector
import kotlin.random.Random
import kotlin.time.Duration.Companion.hours
import kotlin.time.TimeMark
import kotlin.time.TimeSource
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock

/** The user's settings for the way into Tor. Everything empty means that Smart Connect decides. */
data class ConnectChoices(
    val transport: Transport? = null,
    val ownBridges: List<BridgeLine> = emptyList(),
) {
    val isAutomatic: Boolean get() = transport == null && ownBridges.isEmpty()
}

/** Smart Connect with the parts of this phone: where it is, what is reachable, and the Tor program. */
internal class SmartConnector(
    private val engine: TorEngine,
    private val phone: Phone,
    private val networks: NetworkMonitor,
    private val memory: NetworkMemoryStore,
    private val countries: CountryFinder,
    private val bridges: BridgeStore,
    private val moat: MoatClient,
    private val refresher: BridgeRefresher,
    private val choices: suspend () -> ConnectChoices,
    private val log: (String) -> Unit,
    private val servers: ServerCheck = SocketServerCheck(),
    private val traffic: TrafficMeter = TrafficMeter(::measureTraffic),
    private val timeSource: TimeSource = TimeSource.Monotonic,
) : Connector {
    private val connecting = Mutex()
    private var torRuns = false
    private var lastQuestion: Question? = null

    /** When Smart Connect asked Tor's bridge service on its own, and on which network. */
    private class Question(val networkKey: String, val asked: TimeMark)

    override suspend fun connect(request: ConnectRequest, onProgress: (ConnectProgress) -> Unit): ConnectOutcome =
        connecting.withLock {
            if (!canRunTor()) return ConnectOutcome.Failed(FailReason.WRONG_APP_FILE)
            val choices = choices()
            val country = countries.find()
            log("Smart Connect plans for ${country?.let { "${it.code} (${it.source})" } ?: "an unknown country"}")
            val known = bridges.load(country?.code)
            val ladder = ladder(choices, country?.code, known.advice)
            val attempts = TorAttemptRunner(engine, request.socksPort, request.exitCountry, traffic, log)
            val report = ProgressReport(onProgress, log)
            val climber = Climber(attempts, country?.code, report)

            val probe = probe(BridgeSources(choices.ownBridges, country = known.country, snapshot = known.others))
            var result = request.tryFirst?.takeIf { it in ladder.transports }
                ?.let { climber.climb(Ladder.of(listOf(it)), probe) }
            if (result == null || result.maySucceedOnAnotherWay) result = climber.climb(ladder, probe)
            if (result is Failed && result.reason == Reason.NOTHING_GOT_THROUGH) {
                if (probe.clockLooksWrong) {
                    result = result.copy(reason = Reason.WRONG_CLOCK)
                } else if (choices.isAutomatic) {
                    result = climber.climbWithFreshBridges(ladder, probe, result)
                }
            }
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

    private fun ladder(choices: ConnectChoices, country: String?, advice: CountryBridges?): Ladder = when {
        choices.ownBridges.isNotEmpty() -> Ladder.of(choices.ownBridges.map { it.transport }.distinct())
        choices.transport != null -> Ladder.of(listOf(choices.transport))
        else -> Ladder.forCountry(country, advice?.transports.orEmpty())
    }

    private fun probe(sources: BridgeSources) = BridgeProbe(sources, BridgeSelector(Random.Default), servers)

    private fun isOnline() = networks.status.value is NetworkStatus.Online

    /** The parts that all ladders of one connect share. */
    private inner class Climber(
        private val attempts: TorAttemptRunner,
        private val country: String?,
        private val report: ProgressReport,
    ) {
        /** The caller cancels this when the phone really is offline; a gap of a moment is waited out. */
        suspend fun climb(ladder: Ladder, probe: BridgeProbe): SmartConnectResult {
            val runner = SmartConnectRunner(
                attempts, probe, probe::linesFor, memory, ::isOnline, timeSource = timeSource,
            )
            while (true) {
                networks.status.first { it is NetworkStatus.Online }
                if (!ladder.needsReachabilityCheck) probe.checkFronts(ladder.transports.first())
                val result = runner.connect(ladder, phone.networkKey(country), report::onEvent)
                if (result != SmartConnectResult.NoInternet) return result
            }
        }

        /** The last resort after [failed]: ask Tor for bridges and try those that are new. */
        suspend fun climbWithFreshBridges(ladder: Ladder, probe: BridgeProbe, failed: Failed): SmartConnectResult {
            val answer = askForBridges() as? BridgeAnswer.Received ?: return failed
            val lines = probe.unused(answer.lines)
            val freshLadder = ladder.only(lines.map { it.transport })
            var result = failed
            if (freshLadder.steps.isNotEmpty()) {
                when (val second = climb(freshLadder, probe(BridgeSources(country = lines)))) {
                    is SmartConnectResult.Connected -> return second
                    is Failed -> result = failed + second
                    else -> Unit
                }
            }
            return if (answer.clockIsWrong) result.copy(reason = Reason.WRONG_CLOCK) else result
        }

        /** A connection that is always on fails again and again, and must not ask every time. */
        private suspend fun askForBridges(): BridgeAnswer? {
            val networkKey = phone.networkKey(country)
            val last = lastQuestion
            if (last?.networkKey == networkKey && last.asked.elapsedNow() < ASK_AGAIN_AFTER) return null
            lastQuestion = Question(networkKey, timeSource.markNow())
            return moat.askForBridges(country)
        }
    }

    private fun outcome(result: SmartConnectResult, attempts: TorAttemptRunner): ConnectOutcome = when (result) {
        is SmartConnectResult.Connected -> {
            val port = attempts.socksPort
            ConnectOutcome.Ready(
                CheckedTorSession(checkNotNull(attempts.session), result.transport, port, traffic) {
                    refresher.refreshIfOld(TorHttp(port))
                },
            )
        }
        is Failed -> ConnectOutcome.Failed(
            reason = when (result.reason) {
                Reason.NOTHING_GOT_THROUGH -> FailReason.NOTHING_GOT_THROUGH
                Reason.TOR_STOPPED -> FailReason.TOR_STOPPED
                Reason.WRONG_CLOCK -> FailReason.WRONG_CLOCK
            },
            furthestPercent = result.furthestPercent,
            transport = result.transport,
            attempts = result.attempts,
        )
        SmartConnectResult.NoBridges -> ConnectOutcome.Failed(FailReason.NO_BRIDGES)
        SmartConnectResult.NoInternet -> error("climb waits for a network")
    }

    private companion object {
        val ASK_AGAIN_AFTER = 1.hours
    }
}

/** With a wrong clock every other way would fail as well. */
private val SmartConnectResult.maySucceedOnAnotherWay: Boolean
    get() = this !is SmartConnectResult.Connected && (this as? Failed)?.reason != Reason.WRONG_CLOCK

/** Both ladders of one connect as one failure. */
private operator fun Failed.plus(second: Failed): Failed = maxOf(this, second, compareBy { it.furthestPercent }).copy(
    reason = if (second.reason == Reason.WRONG_CLOCK) Reason.WRONG_CLOCK else reason,
    attempts = attempts + second.attempts,
)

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
