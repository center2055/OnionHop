package io.github.center2055.onionhop.core.smart

import io.github.center2055.onionhop.core.Attempt
import io.github.center2055.onionhop.core.Bootstrap
import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.core.smart.SmartConnectEvent.AttemptFailed
import io.github.center2055.onionhop.core.smart.SmartConnectEvent.CheckingReachability
import io.github.center2055.onionhop.core.smart.SmartConnectEvent.CheckingTraffic
import io.github.center2055.onionhop.core.smart.SmartConnectEvent.Connecting
import io.github.center2055.onionhop.core.smart.SmartConnectEvent.Planned
import io.github.center2055.onionhop.core.smart.SmartConnectEvent.ReachabilityChecked
import io.github.center2055.onionhop.core.tor.BootstrapStage
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.delay
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.withContext
import kotlin.time.Duration.Companion.milliseconds
import kotlin.time.Duration.Companion.seconds
import kotlin.time.TimeSource

/** The next Tor uses the same data directory and SOCKS port, so the last one gets a moment to let go of them. */
private val PAUSE_BETWEEN_ATTEMPTS = 1.seconds

/** Runs one Tor at a time. */
interface AttemptRunner {
    /**
     * Starts a fresh Tor for [attempt] when collected and reports its progress. The flow ends when that Tor exits
     * and fails if it cannot be started. Tor goes on running after the collection was cancelled, until [stop].
     */
    fun start(attempt: Attempt): Flow<Bootstrap>

    /** Whether websites load through the running Tor; see [checkTraffic]. */
    suspend fun measureTraffic(): TrafficResult

    /** Whether the user has chosen an exit country and Tor knows of no exit there. */
    suspend fun lacksExit(): Boolean

    /** Stops the running Tor, if any, and returns when it is gone. Limits its own time: nobody can cancel it. */
    suspend fun stop()
}

/** Where the memory is kept. A store that cannot read or write acts as an empty one and never throws. */
interface NetworkMemoryStore {
    suspend fun read(): NetworkMemory
    suspend fun update(change: (NetworkMemory) -> NetworkMemory)
}

/**
 * Climbs a [Ladder] until websites load through Tor.
 *
 * [selectBridges] returns the lines for one attempt, at most as many as Tor should contact at once. It is asked after
 * the reachability check, so it can use what [probe] found out.
 *
 * One runner is for one connect, also with several ladders: a way that failed on the first is not early on the next.
 */
class SmartConnectRunner(
    private val attempts: AttemptRunner,
    private val probe: ReachabilityProbe,
    private val selectBridges: (Transport) -> List<BridgeLine>,
    private val memory: NetworkMemoryStore,
    private val isOnline: () -> Boolean,
    private val nowMillis: () -> Long = System::currentTimeMillis,
    private val timeSource: TimeSource = TimeSource.Monotonic,
) {
    private val failedWays = mutableSetOf<Transport>()
    private var internetWorks = false

    /**
     * Cancelling stops Tor and remembers nothing about the attempt in progress. Cancel and call again with a new
     * [networkKey] when the phone changes its network. After [SmartConnectResult.Connected] Tor keeps running.
     */
    suspend fun connect(
        ladder: Ladder,
        networkKey: String?,
        onEvent: (SmartConnectEvent) -> Unit,
    ): SmartConnectResult {
        if (!isOnline()) return SmartConnectResult.NoInternet
        val plan = plan(ladder, networkKey, onEvent)
        if (plan.isEmpty()) return SmartConnectResult.NoBridges

        val failures = mutableListOf<AttemptFailed>()
        plan.forEachIndexed { index, attempt ->
            if (index > 0) delay(PAUSE_BETWEEN_ATTEMPTS)
            val failure = tryOnce(attempt, networkKey, onEvent) { bootstrap ->
                if (bootstrap.percent >= WORKING_PERCENT && !internetWorks) {
                    internetWorks = true
                    rememberFailures(networkKey)
                }
                onEvent(Connecting(attempt.transport, index + 1, plan.size, bootstrap))
            } ?: return SmartConnectResult.Connected(attempt.transport)

            currentCoroutineContext().ensureActive()
            val hasNoWayOut = failure.cause == AttemptFailureCause.NO_ROUTE && !internetWorks &&
                !anyAnswers(plan.drop(index + 1))
            if (!isOnline() || hasNoWayOut) {
                failedWays.clear()
                return SmartConnectResult.NoInternet
            }
            failures += failure
            onEvent(failure)
            val result = failed(failures)
            if (result.reason.concernsAllWays) return result
            failedWays += attempt.transport
            rememberFailures(networkKey)
        }
        return failed(failures)
    }

    /**
     * Waits until Tor got through at least once: without internet behind the Wi-Fi all ways fail, and the one that
     * always worked here must not be forgotten for that.
     */
    private suspend fun rememberFailures(networkKey: String?) {
        if (!internetWorks || failedWays.isEmpty()) return
        memory.update { failedWays.fold(it) { known, way -> known.withFailure(networkKey, way, nowMillis()) } }
    }

    private suspend fun plan(
        ladder: Ladder,
        networkKey: String?,
        onEvent: (SmartConnectEvent) -> Unit,
    ): List<Attempt> {
        val remembered = memory.read()
        val ordered = sinkUnreachable(ladder, onEvent)
            .sinkFailed(remembered.failed(networkKey, nowMillis()) + failedWays)
            .promote(remembered.winner(networkKey, nowMillis()).takeUnless { it in failedWays })
        val plan = ordered.steps.mapNotNull { step ->
            val bridges = if (step.transport == Transport.DIRECT) emptyList() else selectBridges(step.transport)
            Attempt(step.transport, bridges, step.budget.inWholeMilliseconds)
                .takeIf { step.transport == Transport.DIRECT || bridges.isNotEmpty() }
        }
        onEvent(Planned(plan.map { it.transport }))
        return plan
    }

    private suspend fun sinkUnreachable(ladder: Ladder, onEvent: (SmartConnectEvent) -> Unit): Ladder {
        if (!ladder.needsReachabilityCheck) return ladder
        onEvent(CheckingReachability)
        val reachable = measureReachability(ladder.transports - Transport.DIRECT, probe)
        onEvent(ReachabilityChecked(reachable))
        return ladder.sinkUnreachable(reachable)
    }

    /** Tor's relays need IPv4. On a network that has only IPv6 the servers in front of the bridges can still answer. */
    private suspend fun anyAnswers(attempts: List<Attempt>): Boolean {
        val ways = attempts.map { it.transport }.distinct() - Transport.DIRECT
        return measureReachability(ways, probe).values.any { it > 0 }
    }

    /** One attempt. Returns null with Tor running if it worked; in every other case Tor is stopped. */
    private suspend fun tryOnce(
        attempt: Attempt,
        networkKey: String?,
        onEvent: (SmartConnectEvent) -> Unit,
        onBootstrap: suspend (Bootstrap) -> Unit,
    ): AttemptFailed? {
        val started = timeSource.markNow()
        var connected = false
        try {
            onBootstrap(NOT_STARTED)
            val budget = attempt.budgetMillis.milliseconds
            // Only for direct Tor: the transport programs report their connections later or not at all.
            val answerLimit = if (attempt.transport == Transport.DIRECT) DIRECT_ANSWER_LIMIT else budget
            val end = awaitBootstrap(attempts.start(attempt), budget, answerLimit, timeSource, onBootstrap)
            val problem = end.failure ?: trafficFailure(attempt.transport, onEvent)
            if (problem != null) {
                val cause = if (lacksExit(end.last)) AttemptFailureCause.NO_EXIT else problem
                return AttemptFailed(attempt.transport, cause, end.last, started.elapsedNow())
            }
            memory.update { it.withSuccess(networkKey, attempt.transport, nowMillis()) }
            connected = true
            return null
        } finally {
            if (!connected) withContext(NonCancellable) { attempts.stop() }
        }
    }

    /** Before it loads the relays, Tor does not need an exit, so then something else was in the way. */
    private suspend fun lacksExit(last: Bootstrap): Boolean =
        last.percent >= BootstrapStage.LOADING_RELAYS.from && nullOnFailure { attempts.lacksExit() } == true

    private suspend fun trafficFailure(
        transport: Transport,
        onEvent: (SmartConnectEvent) -> Unit,
    ): AttemptFailureCause? {
        onEvent(CheckingTraffic(transport))
        val carriesTraffic = nullOnFailure { attempts.measureTraffic() }?.carriesTraffic == true
        return if (carriesTraffic) null else AttemptFailureCause.NO_TRAFFIC
    }

    private fun failed(failures: List<AttemptFailed>): SmartConnectResult.Failed {
        val furthest = failures.maxBy { it.last.percent }
        val last = failures.last().cause
        val reason = when {
            last == AttemptFailureCause.WRONG_CLOCK -> SmartConnectResult.Reason.WRONG_CLOCK
            last == AttemptFailureCause.NO_EXIT -> SmartConnectResult.Reason.NO_EXIT
            failures.all { it.cause == AttemptFailureCause.TOR_STOPPED } -> SmartConnectResult.Reason.TOR_STOPPED
            else -> SmartConnectResult.Reason.NOTHING_GOT_THROUGH
        }
        val ways = failures.distinctBy { it.transport }.size
        return SmartConnectResult.Failed(reason, furthest.transport, furthest.last.percent, ways)
    }
}
