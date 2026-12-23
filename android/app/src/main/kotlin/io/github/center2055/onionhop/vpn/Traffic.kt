package io.github.center2055.onionhop.vpn

/** Bytes that the apps have sent and received through the tunnel. */
data class Traffic(val sent: Long, val received: Long) {
    operator fun plus(other: Traffic) = Traffic(sent + other.sent, received + other.received)

    companion object {
        val None = Traffic(0, 0)
    }
}

/** The [total] of this connection at a time of the clock that also runs while the phone sleeps. */
data class TrafficReading(val total: Traffic, val atMillis: Long)

/**
 * Adds up what the engines of one tunnel have moved. Each one counts from zero, and on phones with 32 bits it does so
 * again after 4 GB, so a smaller number means a new start. To notice that it has to be read now and then.
 */
internal class TrafficCount {
    private var before = Traffic.None
    private var last = Traffic.None

    /** [now] is what the engine counts at this moment, and nothing after it has stopped. */
    fun read(now: Traffic): Traffic {
        before += Traffic(
            sent = if (now.sent < last.sent) last.sent else 0,
            received = if (now.received < last.received) last.received else 0,
        )
        last = now
        return before + now
    }
}
