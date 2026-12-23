package io.github.center2055.onionhop.core.smart

import io.github.center2055.onionhop.core.Bootstrap
import kotlin.time.Duration
import kotlin.time.Duration.Companion.minutes
import kotlin.time.Duration.Companion.seconds

/** Tor's "handshake_done". Cached directory data cannot reach it: it needs a working connection to a relay. */
internal const val WORKING_PERCENT = 15

/** Tor's "conn_done": a relay has accepted a connection. */
private const val ANSWERED_PERCENT = 10

/** Even a slow network opens one of several connections in this time. If not, something blocks all relays. */
internal val DIRECT_ANSWER_LIMIT = 30.seconds
private val STALL_LIMIT = 60.seconds
private val LONGEST_ATTEMPT = 4.minutes

/** A network that has just come up may have no route for a moment. */
internal val NO_ROUTE_LIMIT = 10.seconds

/**
 * When an attempt ends, counted from its start, if nothing more happens. Tor that got through gets more time than
 * its [budget] for as long as it keeps moving; [progressAt] is when the percentage last rose. Without any answer it
 * ends at [answerLimit] if that is earlier.
 */
internal fun attemptEndsAt(
    budget: Duration,
    percent: Int,
    progressAt: Duration,
    answerLimit: Duration = budget,
): Duration = when {
    percent < ANSWERED_PERCENT -> minOf(budget, answerLimit)
    percent < WORKING_PERCENT -> budget
    else -> maxOf(budget, minOf(progressAt + STALL_LIMIT, LONGEST_ATTEMPT))
}

/** One English sentence for the log that says how far a timed-out attempt got. */
fun describeTimeout(last: Bootstrap): String {
    val stage = when (last.percent) {
        in Int.MIN_VALUE..0 -> "nothing answered"
        in 1..4 -> "the transport program did not get going"
        in 5..9 -> "no connection to a bridge or relay got through"
        in 10..19 -> "a connection was made, but the handshake through it did not finish"
        else -> "the route works, but the download through it stalled"
    }
    val summary = last.summary.trim().trimEnd('.')
    val detail = if (summary.isEmpty()) "" else " ($summary)"
    return "Timed out at ${last.percent}%$detail: $stage."
}
