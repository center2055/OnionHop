package io.github.center2055.onionhop.core.tor

/**
 * Tor honours one new identity in ten seconds and quietly delays the next one. This follows Tor's own bookkeeping, so
 * the app can say how long that takes. [now] is a clock in milliseconds that never goes back.
 */
class NewIdentityLimit(private val now: () -> Long) {
    private var lastHonored: Long? = null

    /** Milliseconds until a request made now takes effect. */
    @Synchronized
    fun request(): Long {
        val now = now()
        val last = lastHonored
        // While one is delayed, Tor merges further ones into it: lastHonored is then in the future.
        val effective = when {
            last == null || now >= last + INTERVAL_MILLIS -> now
            now < last -> last
            else -> last + INTERVAL_MILLIS
        }
        lastHonored = effective
        return effective - now
    }

    companion object {
        const val INTERVAL_MILLIS = 10_000L
    }
}
