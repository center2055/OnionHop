package io.github.center2055.onionhop.core.smart

import io.github.center2055.onionhop.core.Bootstrap
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull
import kotlin.time.Duration
import kotlin.time.TimeSource

private const val DONE_PERCENT = 100
private const val CLOCK_SKEW = "CLOCK_SKEW"
private const val NO_ROUTE = "NOROUTE"

/** How starting Tor ended: [failure] is null if it is ready, [last] is the last thing it reported. */
internal data class BootstrapEnd(val last: Bootstrap, val failure: AttemptFailureCause?)

/** Follows [updates] until Tor is ready, stops or runs out of time. */
internal suspend fun awaitBootstrap(
    updates: Flow<Bootstrap>,
    budget: Duration,
    answerLimit: Duration,
    timeSource: TimeSource,
    onUpdate: suspend (Bootstrap) -> Unit,
): BootstrapEnd = coroutineScope {
    val started = timeSource.markNow()
    val received = Channel<Bootstrap>(Channel.UNLIMITED)
    val collector = launch {
        nullOnFailure { updates.collect(received::send) }
        received.close()
    }
    var last = NOT_STARTED
    var progressAt = Duration.ZERO
    var clockSkewed = false
    // Before the first connection only the phone itself can say this. Later it may be about a single relay.
    var noRouteAt: Duration? = null
    var failure: AttemptFailureCause? = null
    while (last.percent < DONE_PERCENT && failure == null) {
        val endsAt = noRouteAt?.plus(NO_ROUTE_LIMIT) ?: attemptEndsAt(budget, last.percent, progressAt, answerLimit)
        val next = withTimeoutOrNull(endsAt - started.elapsedNow()) { received.receiveCatching() }
        val update = next?.getOrNull()
        if (update != null) {
            if (update.percent > last.percent) progressAt = started.elapsedNow()
            clockSkewed = clockSkewed || update.reason == CLOCK_SKEW
            val hasNoRoute = update.percent == 0 && update.reason == NO_ROUTE
            noRouteAt = if (hasNoRoute) noRouteAt ?: started.elapsedNow() else null
            last = update
            onUpdate(update)
        } else {
            failure = when {
                clockSkewed -> AttemptFailureCause.WRONG_CLOCK
                noRouteAt != null -> AttemptFailureCause.NO_ROUTE
                next == null -> AttemptFailureCause.TIMED_OUT
                else -> AttemptFailureCause.TOR_STOPPED
            }
        }
    }
    collector.cancel()
    BootstrapEnd(last, failure)
}

internal val NOT_STARTED = Bootstrap(percent = 0, tag = "")
