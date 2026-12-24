package io.github.center2055.onionhop.core

/** The ways into the Tor network this app has. [id] is Tor's name for the transport; [DIRECT] and [VANILLA] have none. */
enum class Transport(val id: String) {
    DIRECT("direct"),
    OBFS4("obfs4"),
    WEBTUNNEL("webtunnel"),
    SNOWFLAKE("snowflake"),
    MEEK("meek_lite"),

    /** Relays that are not in the public list, spoken to like all others. */
    VANILLA("vanilla");

    /** Whether lyrebird carries the connection. Without it, the provider can see that it is Tor. */
    val isPluggable: Boolean get() = this != DIRECT && this != VANILLA
}

/**
 * One checked bridge line. [raw] is the line as it goes into the torrc, without the word "Bridge". For a vanilla bridge
 * it starts with the address.
 */
data class BridgeLine(
    val raw: String,
    val transport: Transport,
    val host: String,
    val port: Int,
    val fingerprint: String?,
    val args: Map<String, String>,
)

/** One step of the connection ladder: a fresh Tor with these bridges and this much time. */
data class Attempt(
    val transport: Transport,
    val bridges: List<BridgeLine>,
    val budgetMillis: Long,
)

/** Where Tor is while it starts: its own percent (0..100) and tag, such as "loading_descriptors". */
data class Bootstrap(
    val percent: Int,
    val tag: String,
    val summary: String = "",
    val warning: String? = null,
    val reason: String? = null,
)
