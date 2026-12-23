package io.github.center2055.onionhop.core.smart

import kotlinx.coroutines.flow.filter
import kotlinx.coroutines.flow.flow
import kotlinx.coroutines.flow.merge
import kotlinx.coroutines.flow.take
import kotlinx.coroutines.withTimeoutOrNull
import kotlin.time.Duration.Companion.seconds

private const val REQUESTS_PER_ROUND = 3
private const val REQUIRED_ANSWERS = 2

/** Long enough for Tor to move a stalled stream to a new circuit two or three times, so slow Snowflake passes. */
private val ROUND_BUDGET = 25.seconds

/** Asked in this order, [REQUESTS_PER_ROUND] at a time. */
internal val TRAFFIC_CHECK_URLS = listOf(
    "https://check.torproject.org/api/ip",
    "https://api.ipify.org",
    "https://checkip.amazonaws.com",
    "https://icanhazip.com",
    "https://www.torproject.org/",
    "https://ifconfig.me/ip",
)

data class TrafficResult(val answered: Int, val asked: Int) {
    val carriesTraffic: Boolean get() = answered >= REQUIRED_ANSWERS
}

/**
 * Whether websites really load through Tor, which can report 100 % while nearly nothing gets through (#98).
 * [request] fetches a URL over Tor's SOCKS port and returns true for any HTTP status. It must be cancellable.
 */
suspend fun checkTraffic(request: suspend (url: String) -> Boolean): TrafficResult {
    var result = TrafficResult(answered = 0, asked = 0)
    for (urls in TRAFFIC_CHECK_URLS.chunked(REQUESTS_PER_ROUND)) {
        val answers = countAnswers(urls, enough = REQUIRED_ANSWERS - result.answered, request)
        result = TrafficResult(result.answered + answers, result.asked + urls.size)
        if (result.carriesTraffic) break
    }
    return result
}

private suspend fun countAnswers(urls: List<String>, enough: Int, request: suspend (String) -> Boolean): Int {
    var answers = 0
    withTimeoutOrNull(ROUND_BUDGET) {
        urls.map { url -> flow { emit(nullOnFailure { request(url) } == true) } }
            .merge()
            .filter { it }
            .take(enough)
            .collect { answers++ }
    }
    return answers
}
