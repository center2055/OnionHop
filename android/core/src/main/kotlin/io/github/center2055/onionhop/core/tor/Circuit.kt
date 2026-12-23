package io.github.center2055.onionhop.core.tor

data class Relay(val fingerprint: String, val nickname: String?)

/** A path through the Tor network, from this phone outwards. */
data class Circuit(
    val id: String,
    val status: String,
    val path: List<Relay>,
    val flags: Set<String>,
    val purpose: String?,
    val reason: String?,
) {
    /** Built to its end. Tor also uses circuits of a single relay, but only to load its lists. */
    val isComplete get() = status == BUILT && path.size >= FULL_LENGTH
    val hasFailed get() = status == FAILED

    /** Whether Tor would send ordinary connections to websites through this circuit. */
    val carriesTraffic
        get() = isComplete && purpose in TRAFFIC_PURPOSES &&
            "IS_INTERNAL" !in flags && "ONEHOP_TUNNEL" !in flags

    companion object {
        private const val BUILT = "BUILT"
        private const val FAILED = "FAILED"
        private const val FULL_LENGTH = 3
        private val TRAFFIC_PURPOSES = setOf("GENERAL", "CONFLUX_LINKED")
        private val RELAY = Regex("""\$([0-9A-Fa-f]{40})(?:[~=]([A-Za-z0-9]{1,19}))?""")

        /** Reads one line of a CIRC event or of GETINFO circuit-status. */
        fun parse(line: String): Circuit? {
            val words = ControlText.words(line)
            val (id, status) = words.plain.takeIf { it.size >= 2 } ?: return null
            return Circuit(
                id = id,
                status = status,
                path = words.plain.getOrNull(2)?.split(',')?.map { relay(it) ?: return null }.orEmpty(),
                flags = words.named["BUILD_FLAGS"]?.split(',')?.toSet().orEmpty(),
                purpose = words.named["PURPOSE"],
                reason = words.named["REASON"],
            )
        }

        fun parseAll(circuitStatus: String): List<Circuit> = circuitStatus.lines().mapNotNull(::parse)

        private fun relay(text: String): Relay? = RELAY.matchEntire(text)?.let { match ->
            Relay(match.groupValues[1].uppercase(), match.groupValues[2].ifEmpty { null })
        }
    }
}

/** The circuits for ordinary connections. The first one is the one that a new connection most likely takes. */
fun List<Circuit>.forTraffic(): List<Circuit> =
    filter { it.carriesTraffic }.sortedByDescending { it.id.toLongOrNull() ?: 0 }

/**
 * The ids of the circuits with an open connection to [server] (host:port), from the answer to GETINFO stream-status.
 * The other lines tell where the user's apps go, so nothing of them is kept.
 */
fun circuitsTo(server: String, streamStatus: String): Set<String> = streamStatus.lineSequence()
    .map { it.split(' ') }
    .filter { it.size >= STREAM_WORDS && it[1] == "SUCCEEDED" && it[3] == server }
    .map { it[2] }
    .toSet()

/** id status circuit target */
private const val STREAM_WORDS = 4

/** The address in the answer to GETINFO ns/id/..., or null for a relay that is not in the public list. */
fun relayAddress(networkStatus: String): String? = networkStatus.lineSequence()
    .firstOrNull { it.startsWith("r ") }?.split(' ')?.getOrNull(ROUTER_ADDRESS)

/** r nickname identity digest date time address orport dirport */
private const val ROUTER_ADDRESS = 6
