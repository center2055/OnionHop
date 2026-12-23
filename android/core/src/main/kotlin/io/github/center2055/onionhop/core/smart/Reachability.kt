package io.github.center2055.onionhop.core.smart

import io.github.center2055.onionhop.core.Transport
import java.util.concurrent.ConcurrentHashMap
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull
import kotlin.time.Duration.Companion.seconds

private val REACHABILITY_BUDGET = 10.seconds

fun interface ReachabilityProbe {
    /** How many servers of [transport] answer on this network, or null if that cannot be told. Must be cancellable. */
    suspend fun countReachable(transport: Transport): Int?
}

/** Measures all [transports] at once. One that fails or does not finish in time is missing, which is not 0. */
internal suspend fun measureReachability(
    transports: List<Transport>,
    probe: ReachabilityProbe,
): Map<Transport, Int> {
    val counts = ConcurrentHashMap<Transport, Int>()
    withTimeoutOrNull(REACHABILITY_BUDGET) {
        transports.forEach { transport ->
            launch { nullOnFailure { probe.countReachable(transport) }?.let { counts[transport] = it } }
        }
    }
    return counts.toMap()
}
