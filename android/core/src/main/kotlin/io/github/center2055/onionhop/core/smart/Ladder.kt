package io.github.center2055.onionhop.core.smart

import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.core.Transport.DIRECT
import io.github.center2055.onionhop.core.Transport.MEEK
import io.github.center2055.onionhop.core.Transport.OBFS4
import io.github.center2055.onionhop.core.Transport.SNOWFLAKE
import io.github.center2055.onionhop.core.Transport.VANILLA
import io.github.center2055.onionhop.core.Transport.WEBTUNNEL
import kotlin.time.Duration
import kotlin.time.Duration.Companion.seconds

private val DIRECT_BUDGET = 30.seconds

/** Nothing speaks against direct Tor there, so it gets the time a slow network needs. */
private val DIRECT_BUDGET_UNKNOWN_COUNTRY = 90.seconds

/** One way into Tor and the time it has without progress. */
data class Step(val transport: Transport, val budget: Duration)

/** The ways into Tor in the order in which they are tried. Reordering never adds or loses a step. */
data class Ladder(val risk: Risk, val steps: List<Step>) {

    val transports: List<Transport> get() = steps.map { it.transport }

    /** Measuring first pays off only where a wrong first step is likely and there is a choice. */
    val needsReachabilityCheck: Boolean
        get() = directIsLast && steps.count { it.transport != DIRECT } > 1

    /** Direct Tor is visible to the provider, so there it stays behind even the dead bridges. */
    private val directIsLast: Boolean get() = risk >= Risk.RESTRICTED

    /** So are vanilla bridges. Among the user's own ones, those that hide Tor go first. */
    private val vanillaIsLast: Boolean get() = transports.any { it.isPluggable }

    /** Whether [transport] may be tried before all others because it worked a moment ago, perhaps in another country. */
    fun mayStartWith(transport: Transport): Boolean =
        transport in transports && !(transport == DIRECT && directIsLast) && !(transport == VANILLA && vanillaIsLast)

    /**
     * Moves transports without a single reachable server to the end. A missing transport was not measured and stays.
     * The numbers never rank: 2 Snowflake fronts must not lose to 40 obfs4 bridges that answer now and are cut later.
     */
    fun sinkUnreachable(reachable: Map<Transport, Int>): Ladder = moveBack(reachable.filterValues { it <= 0 }.keys)

    /** Moves transports that failed on this network a short while ago to the end. */
    fun sinkFailed(failed: Set<Transport>): Ladder = moveBack(failed)

    /**
     * Moves the transport that worked on this network to the front, if the ladder has it. Not vanilla bridges, or one
     * success would keep those that hide Tor from being tried again.
     */
    fun promote(winner: Transport?): Ladder {
        if (winner == VANILLA && vanillaIsLast) return this
        val (first, rest) = steps.partition { it.transport == winner }
        return copy(steps = first + rest)
    }

    /** Leaves out all other transports. */
    fun only(transports: Collection<Transport>): Ladder = copy(steps = steps.filter { it.transport in transports })

    private fun moveBack(transports: Set<Transport>): Ladder {
        val (back, front) = steps.partition { it.transport in transports }
        val moved = front + back
        if (!directIsLast) return copy(steps = moved)
        val (direct, bridges) = moved.partition { it.transport == DIRECT }
        return copy(steps = bridges + direct)
    }

    companion object {
        /**
         * The ladder for [country], an upper-case ISO code or null. [torMapOrder] is what Tor's circumvention map
         * lists for that country; empty if it does not list it. Vanilla bridges are never in it: they
         * show the provider that Tor is used, so only the user may choose them.
         */
        fun forCountry(country: String?, torMapOrder: List<Transport> = emptyList()): Ladder {
            val listedByTor = if (torMapOrder.isEmpty()) Risk.UNKNOWN else Risk.MODERATE
            val risk = maxOf(riskOf(country), listedByTor)
            val preferred = torMapOrder.ifEmpty { builtInOrder(country) }
            val bridges = (preferred + fallbacks(risk)).distinct().filter { it.isPluggable }
            return Ladder(
                risk,
                when (risk) {
                    Risk.UNKNOWN, Risk.MODERATE -> listOf(DIRECT) + bridges
                    Risk.RESTRICTED -> bridges + DIRECT
                    // Never automatically: it hardly ever works there and shows the provider plain Tor.
                    Risk.SEVERE -> bridges
                }.map { Step(it, budget(it, risk)) },
            )
        }

        /**
         * The ladder for ways the user picked: one bridge type, direct Tor, or the types of their own bridges. A type
         * is there once for each attempt it gets, because one attempt can use only a few bridges.
         */
        fun of(transports: List<Transport>): Ladder =
            Ladder(Risk.UNKNOWN, transports.map { Step(it, budget(it, Risk.UNKNOWN)) })

        private fun fallbacks(risk: Risk): List<Transport> = when (risk) {
            Risk.UNKNOWN, Risk.MODERATE -> listOf(OBFS4, SNOWFLAKE, WEBTUNNEL)
            Risk.RESTRICTED -> listOf(SNOWFLAKE, WEBTUNNEL, OBFS4)
            Risk.SEVERE -> listOf(SNOWFLAKE, WEBTUNNEL, OBFS4, MEEK)
        }

        private fun budget(transport: Transport, risk: Risk): Duration = when (transport) {
            DIRECT -> if (risk == Risk.UNKNOWN) DIRECT_BUDGET_UNKNOWN_COUNTRY else DIRECT_BUDGET
            OBFS4, WEBTUNNEL, VANILLA -> 45.seconds
            MEEK -> 60.seconds
            SNOWFLAKE -> 90.seconds
        }
    }
}
