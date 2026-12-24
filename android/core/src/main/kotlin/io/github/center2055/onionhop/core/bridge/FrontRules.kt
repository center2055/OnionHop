package io.github.center2055.onionhop.core.bridge

import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.core.Transport

/** One entry of meek's `targets=url|front1+front2,url2|front3`. */
internal data class MeekTarget(val url: String, val fronts: List<String>) {
    override fun toString(): String = "$url|${fronts.joinToString("+")}"
}

internal fun parseMeekTargets(value: String): List<MeekTarget>? = value.split(',').map { target ->
    if ('|' !in target) return null
    MeekTarget(target.substringBefore('|'), target.substringAfter('|').split('+'))
}

private const val AMP_BROKER = "https://snowflake-broker.torproject.net/"
private const val AMP_CACHE = "https://cdn.ampproject.org/"
private const val AMP_FRONT = "www.google.com"

/** Names that the transport looks up and contacts. Empty for the kinds that use the address of the line. */
fun BridgeLine.contactHosts(): List<String> = when (transport) {
    Transport.DIRECT, Transport.OBFS4, Transport.VANILLA -> emptyList()
    Transport.WEBTUNNEL -> listOfNotNull(args["addr"]?.substringBeforeLast(':')?.removeSurrounding("[", "]") ?: args["url"]?.let(::webHost))
    Transport.SNOWFLAKE, Transport.MEEK ->
        allFronts().ifEmpty { listOfNotNull((args["url"] ?: args["sqsqueue"])?.let(::webHost)) }
}

/**
 * Fronts that can be tested through the CDN of the line and removed with [withoutFronts].
 * Lines over Amazon SQS or an AMP cache have none, because they need exactly the host they name.
 */
fun BridgeLine.removableFronts(): List<String> =
    if ("sqsqueue" in args || "ampcache" in args) emptyList() else allFronts()

/** A front and the `Host` that a request through it must name. */
data class FrontCheck(val front: String, val host: String)

/** One entry for each of the [removableFronts]. */
fun BridgeLine.frontChecks(): List<FrontCheck> {
    if (removableFronts().isEmpty()) return emptyList()
    val targets = args["targets"]?.let(::parseMeekTargets) ?: listOf(MeekTarget(args["url"].orEmpty(), allFronts()))
    return targets.flatMap { target ->
        webHost(target.url)?.let { host -> target.fronts.map { FrontCheck(it, host) } }.orEmpty()
    }
}

/** Drops the [dead] fronts. The line stays as it is if no front would be left, since the test itself may be blocked. */
fun BridgeLine.withoutFronts(dead: Set<String>): BridgeLine {
    val alive = removableFronts().filterNot { front -> dead.any { it.equals(front, ignoreCase = true) } }
    if (alive.isEmpty() || alive.size == removableFronts().size) return this

    val targets = args["targets"]?.let(::parseMeekTargets)
    val changed = if (targets != null) {
        val left = targets.map { it.copy(fronts = it.fronts.filter(alive::contains)) }.filter { it.fronts.isNotEmpty() }
        "targets" to left.joinToString(",")
    } else {
        val key = if ("fronts" in args) "fronts" else "front"
        key to alive.joinToString(",")
    }
    return withArgs(args + changed)
}

/**
 * The same Snowflake bridge with the broker behind Google's AMP cache, for networks that block the CDN.
 * Unchanged if the line has another way already or would become too long for Tor.
 */
fun BridgeLine.viaAmpCache(): BridgeLine {
    if (transport != Transport.SNOWFLAKE || "sqsqueue" in args || "ampcache" in args) return this
    val rest = args - setOf("url", "front", "fronts")
    val line = withArgs(rest + linkedMapOf("url" to AMP_BROKER, "ampcache" to AMP_CACHE, "front" to AMP_FRONT))
    return if (torArgumentBytes(line.args.map { (key, value) -> "$key=$value" }) > MAX_ARGUMENT_BYTES) this else line
}

/** Snowflake reads `front` as a list and ignores it beside `fronts`. For meek it is a single host. */
private fun BridgeLine.allFronts(): List<String> = when (transport) {
    Transport.SNOWFLAKE -> (args["fronts"] ?: args["front"])?.split(',').orEmpty()
    Transport.MEEK -> args["targets"]?.let(::parseMeekTargets)?.flatMap { it.fronts } ?: listOfNotNull(args["front"])
    else -> emptyList()
}

private fun BridgeLine.withArgs(args: Map<String, String>): BridgeLine =
    bridgeLine(transport, Endpoint(host, port), fingerprint, args)
