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
                onEvent(Connecting(attempt.transport, index + 1, plan.size, bootstrap))
            } ?: return SmartConnectResult.Connected(attempt.transport)

            currentCoroutineContext().ensureActive()
            if (!isOnline()) return SmartConnectResult.NoInternet
            failures += failure
            onEvent(failure)
            // Every other transport would fail on the same clock, and none of them is to blame.
            if (failure.cause == AttemptFailureCause.WRONG_CLOCK) return failed(failures)
            memory.update { it.withFailure(networkKey, attempt.transport, nowMillis()) }
        }
        return failed(failures)
    }

    private suspend fun plan(
        ladder: Ladder,
        networkKey: String?,
        onEvent: (SmartConnectEvent) -> Unit,
    ): List<Attempt> {
        val remembered = memory.read()
        val ordered = sinkUnreachable(ladder, onEvent)
            .sinkFailed(remembered.failed(networkKey, nowMillis()))
            .promote(remembered.winner(networkKey, nowMillis()))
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

    /** One attempt. Returns null with Tor running if it worked; in every other case Tor is stopped. */
    private suspend fun tryOnce(
        attempt: Attempt,
        networkKey: String?,
        onEvent: (SmartConnectEvent) -> Unit,
        onBootstrap: (Bootstrap) -> Unit,
    ): AttemptFailed? {
        val started = timeSource.markNow()
        var connected = false
        try {
            onBootstrap(NOT_STARTED)
            val budget = attempt.budgetMillis.milliseconds
            val end = awaitBootstrap(attempts.start(attempt), budget, timeSource, onBootstrap)
            val cause = end.failure ?: trafficFailure(attempt.transport, onEvent)
            if (cause != null) return AttemptFailed(attempt.transport, cause, end.last, started.elapsedNow())
            memory.update { it.withSuccess(networkKey, attempt.transport, nowMillis()) }
            connected = true
            return null
        } finally {
            if (!connected) withContext(NonCancellable) { attempts.stop() }
        }
    }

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
        val reason = when {
            failures.last().cause == AttemptFailureCause.WRONG_CLOCK -> SmartConnectResult.Reason.WRONG_CLOCK
            failures.all { it.cause == AttemptFailureCause.TOR_STOPPED } -> SmartConnectResult.Reason.TOR_STOPPED
            else -> SmartConnectResult.Reason.NOTHING_GOT_THROUGH
        }
        return SmartConnectResult.Failed(reason, furthest.transport, furthest.last.percent, failures.size)
    }
}
