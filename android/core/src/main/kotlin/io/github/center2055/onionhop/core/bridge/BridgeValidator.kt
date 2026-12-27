package io.github.center2055.onionhop.core.bridge

import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.core.Transport
import java.net.URI
import java.net.URISyntaxException

/** Why a line cannot be used. The app has one sentence for each. */
enum class BridgeProblem {
    NOT_A_BRIDGE,
    UNKNOWN_TRANSPORT,
    ADDRESS,
    FINGERPRINT,
    FORBIDDEN_CHARACTER,

    /** An argument that is not `key=value`, a key that is there twice, or any argument of a vanilla bridge. */
    ARGUMENT,

    /** obfs4: `cert=` or `iat-mode=` is missing or damaged. */
    CERT,

    /** webtunnel or meek: `url=` or a front is missing or damaged. */
    URL,

    /** snowflake: not exactly one valid way to reach the broker. */
    RENDEZVOUS,
    TOO_LONG,
}

sealed interface BridgeCheck {
    data class Valid(val line: BridgeLine) : BridgeCheck

    data class Invalid(val problem: BridgeProblem, val transport: Transport? = null) : BridgeCheck
}

/**
 * The only way for text to become a [BridgeLine]. One bad line makes Tor refuse its whole configuration, and some
 * snowflake lines end the lyrebird process that all transports share, so every line from any source passes here.
 * [BridgeLine.raw] is put together from the checked parts, never copied from the input.
 */
object BridgeValidator {
    /**
     * In a torrc `#` starts a comment, and `\` at the end of a line joins the next option to it.
     * No real bridge line has these characters.
     */
    private const val FORBIDDEN = "#\\\""
    private val PRINTABLE_ASCII = '!'..'~'

    private const val FINGERPRINT_LENGTH = 40
    private val TRANSPORT_NAME = Regex("[A-Za-z0-9_-]+")
    private val ARGUMENT = Regex("[A-Za-z0-9_-]+=.+")
    private val OBFS4_CERT = Regex("[A-Za-z0-9+/]{70}")
    private val OBFS4_IAT_MODES = setOf("0", "1", "2")
    private val HOST_NAME = Regex("[A-Za-z0-9]([A-Za-z0-9.-]*[A-Za-z0-9])?")

    /** The Snowflake client reads the region from this host name and ends the process if it cannot. */
    private val SQS_HOST = Regex("sqs\\.[A-Za-z0-9_-]+\\.amazonaws\\.com")

    fun check(line: String): BridgeCheck {
        val text = BridgeParser.clean(line)
        if (text.any { it.isISOControl() && it != '\t' }) return BridgeCheck.Invalid(BridgeProblem.FORBIDDEN_CHARACTER)

        val parts = BridgeParser.split(text)
        val transport = Transport.entries.find { it != Transport.DIRECT && it.id == parts.transport }
            ?: return BridgeCheck.Invalid(problemWithoutTransport(parts))
        val endpoint = parts.endpoint ?: return withoutAddress(transport, parts.fingerprint)
        val args = parts.args.associate { it.substringBefore('=') to it.substringAfter('=') }

        val problem = problemInParts(transport, parts, args) ?: problemInArguments(transport, args)
        if (problem != null) return BridgeCheck.Invalid(problem, transport)
        return BridgeCheck.Valid(bridgeLine(transport, endpoint, parts.fingerprint, args))
    }

    /** Any text without the name of a transport counts as a vanilla bridge up to here. */
    private fun withoutAddress(transport: Transport, fingerprint: String?): BridgeCheck =
        if (transport == Transport.VANILLA && !isFingerprint(fingerprint)) BridgeCheck.Invalid(BridgeProblem.NOT_A_BRIDGE)
        else BridgeCheck.Invalid(BridgeProblem.ADDRESS, transport)

    private fun problemWithoutTransport(parts: BridgeParts): BridgeProblem = when {
        parts.endpoint == null -> BridgeProblem.NOT_A_BRIDGE
        !TRANSPORT_NAME.matches(parts.transport) -> BridgeProblem.FORBIDDEN_CHARACTER
        else -> BridgeProblem.UNKNOWN_TRANSPORT
    }

    private fun problemInParts(transport: Transport, parts: BridgeParts, args: Map<String, String>): BridgeProblem? = when {
        !hasValidFingerprint(transport, parts.fingerprint) -> BridgeProblem.FINGERPRINT
        parts.args.any { arg -> arg.any { it !in PRINTABLE_ASCII || it in FORBIDDEN } } -> BridgeProblem.FORBIDDEN_CHARACTER
        !parts.args.all(ARGUMENT::matches) || args.size != parts.args.size -> BridgeProblem.ARGUMENT
        torArgumentBytes(parts.args) > MAX_ARGUMENT_BYTES -> BridgeProblem.TOO_LONG
        else -> null
    }

    /** Only the public meek bridge is published without a fingerprint. */
    private fun hasValidFingerprint(transport: Transport, fingerprint: String?): Boolean =
        if (fingerprint == null) transport == Transport.MEEK else isFingerprint(fingerprint)

    private fun isFingerprint(text: String?): Boolean =
        text != null && text.length == FINGERPRINT_LENGTH && text.all(::isHexDigit)

    private fun problemInArguments(transport: Transport, args: Map<String, String>): BridgeProblem? = when (transport) {
        Transport.OBFS4 -> BridgeProblem.CERT.unless(hasObfs4Keys(args))
        Transport.WEBTUNNEL -> BridgeProblem.URL.unless(isWebUrl(args["url"]))
        Transport.MEEK -> BridgeProblem.URL.unless(hasMeekTargets(args))
        Transport.SNOWFLAKE -> BridgeProblem.RENDEZVOUS.unless(hasOneRendezvous(args))
        Transport.VANILLA -> BridgeProblem.ARGUMENT.unless(args.isEmpty())
        Transport.DIRECT -> BridgeProblem.UNKNOWN_TRANSPORT
    }

    private fun BridgeProblem.unless(valid: Boolean): BridgeProblem? = if (valid) null else this

    private fun hasObfs4Keys(args: Map<String, String>): Boolean =
        args["cert"]?.let(OBFS4_CERT::matches) == true && args["iat-mode"] in OBFS4_IAT_MODES

    private fun hasMeekTargets(args: Map<String, String>): Boolean {
        val targets = args["targets"]?.let(::parseMeekTargets)
            ?: return "targets" !in args && isWebUrl(args["url"]) && args["front"]?.let(HOST_NAME::matches) != false
        return targets.all { isWebUrl(it.url) && it.fronts.all(HOST_NAME::matches) }
    }

    private fun hasOneRendezvous(args: Map<String, String>): Boolean {
        val queue = args["sqsqueue"]
        if (queue != null) {
            return "url" !in args && "ampcache" !in args && "sqscreds" in args && webHost(queue)?.let(SQS_HOST::matches) == true
        }
        val fronts = (args["fronts"] ?: args["front"])?.split(',').orEmpty()
        return isWebUrl(args["url"]) && fronts.all(HOST_NAME::matches) && ("ampcache" !in args || isWebUrl(args["ampcache"]))
    }

    private fun isWebUrl(value: String?): Boolean = value != null && webHost(value) != null
}

/** Host of an http or https URL, or null if it is not one. */
internal fun webHost(url: String): String? {
    val uri = try {
        URI(url)
    } catch (_: URISyntaxException) {
        return null
    }
    return uri.host?.takeIf { uri.scheme.lowercase() in WEB_SCHEMES }
}

private val WEB_SCHEMES = setOf("https", "http")

/** Writes the line in the one form that goes into the torrc. */
internal fun bridgeLine(transport: Transport, endpoint: Endpoint, fingerprint: String?, args: Map<String, String>): BridgeLine {
    val name = transport.id.takeIf { transport != Transport.VANILLA }
    val words = listOfNotNull(name, endpoint.toString(), fingerprint) + args.map { (key, value) -> "$key=$value" }
    return BridgeLine(words.joinToString(" "), transport, endpoint.host, endpoint.port, fingerprint, args)
}
