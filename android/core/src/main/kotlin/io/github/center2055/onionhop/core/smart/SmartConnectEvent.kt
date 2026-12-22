package io.github.center2055.onionhop.core.smart

import io.github.center2055.onionhop.core.Bootstrap
import io.github.center2055.onionhop.core.Transport
import kotlin.time.Duration

enum class AttemptFailureCause { TIMED_OUT, TOR_STOPPED, NO_TRAFFIC, WRONG_CLOCK }

/** What [SmartConnectRunner] is doing, for the screen, the notification and the log. */
sealed interface SmartConnectEvent {
    data object CheckingReachability : SmartConnectEvent

    /** A transport that is missing in [reachable] could not be measured. */
    data class ReachabilityChecked(val reachable: Map<Transport, Int>) : SmartConnectEvent

    /** The final order, without transports that have no bridges. */
    data class Planned(val transports: List<Transport>) : SmartConnectEvent

    /** Sent at the start of attempt [number] of [total] and with every report from Tor. */
    data class Connecting(
        val transport: Transport,
        val number: Int,
        val total: Int,
        val bootstrap: Bootstrap,
    ) : SmartConnectEvent

    data class CheckingTraffic(val transport: Transport) : SmartConnectEvent

    data class AttemptFailed(
        val transport: Transport,
        val cause: AttemptFailureCause,
        val last: Bootstrap,
        val after: Duration,
    ) : SmartConnectEvent
}

sealed interface SmartConnectResult {
    /** Tor runs and websites load through it. Stopping it is now up to the caller. */
    data class Connected(val transport: Transport) : SmartConnectResult

    data object NoInternet : SmartConnectResult

    /** No transport of the ladder has a single bridge, so nothing was tried. */
    data object NoBridges : SmartConnectResult

    /** [transport] is the one that came furthest, up to [furthestPercent]. */
    data class Failed(
        val reason: Reason,
        val transport: Transport,
        val furthestPercent: Int,
        val attempts: Int,
    ) : SmartConnectResult

    enum class Reason { NOTHING_GOT_THROUGH, TOR_STOPPED, WRONG_CLOCK }
}
