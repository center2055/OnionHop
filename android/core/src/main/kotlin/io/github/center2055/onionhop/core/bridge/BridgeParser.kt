package io.github.center2055.onionhop.core.bridge

import io.github.center2055.onionhop.core.Transport

/** An IP address and port as written in a bridge line. [host] has no brackets. */
internal data class Endpoint(val host: String, val port: Int) {
    override fun toString(): String = if (':' in host) "[$host]:$port" else "$host:$port"

    companion object {
        private const val MAX_PORT_DIGITS = 5
        private val PORTS = 1..65535

        fun parse(text: String): Endpoint? {
            val portText = text.substringAfterLast(':', missingDelimiterValue = "")
            if (portText.length !in 1..MAX_PORT_DIGITS || !portText.all(::isDigit)) return null
            val port = portText.toInt().takeIf { it in PORTS } ?: return null

            val address = text.substringBeforeLast(':')
            val bracketed = address.startsWith('[') && address.endsWith(']')
            val host = if (bracketed) address.substring(1, address.length - 1) else address
            if (bracketed != (':' in host) || parseIpLiteral(host) == null) return null
            return Endpoint(host, port)
        }
    }
}

/** The parts of a bridge line as written. Nothing here is checked yet, that is the job of [BridgeValidator]. */
internal data class BridgeParts(
    val transport: String,
    val endpoint: Endpoint?,
    val fingerprint: String?,
    val args: List<String>,
)

/** Splits one line into its parts, forgiving everything that people and web pages do to bridge lines. */
internal object BridgeParser {
    /** Name for a bridge without a transport. Tor itself has no such name. */
    const val PLAIN = "vanilla"

    private const val PREFIX = "Bridge"
    private const val ALIAS_MARK = "-"
    private val TRAILING_PUNCTUATION = charArrayOf(' ', ',', ';', '.')
    /** Written out because Java and Android disagree about what `\s` covers. Pasted text often has no-break spaces. */
    private val BLANK = Regex("[\\s\\p{Z}]+")
    private val MEEK_NAMES = setOf("meek", "meek-azure")

    private val HTML_ENTITY = Regex("&(?:#([0-9]{1,7})|#[xX]([0-9a-fA-F]{1,6})|([a-z]+));")
    private val HTML_NAMES = mapOf("amp" to "&", "lt" to "<", "gt" to ">", "quot" to "\"", "nbsp" to " ")

    /** Decodes HTML entities and drops invisible characters, such as a byte order mark or the marks of right-to-left text. */
    fun clean(line: String): String = decodeHtml(line)
        .filterNot { it.category == CharCategory.FORMAT }
        .trim()

    /** Expects a line that went through [clean]. */
    fun split(line: String): BridgeParts {
        val words = line.trimEnd(*TRAILING_PUNCTUATION).split(BLANK).filter(String::isNotEmpty)
        val tokens = withoutAlias(if (words.firstOrNull().equals(PREFIX, ignoreCase = true)) words.drop(1) else words)

        val name = tokens.firstOrNull()?.takeUnless { ':' in it || '=' in it }
        val afterName = if (name == null) tokens else tokens.drop(1)
        val address = afterName.firstOrNull()?.takeUnless { '=' in it }
        val afterAddress = if (address == null) afterName else afterName.drop(1)
        val fingerprint = afterAddress.firstOrNull()?.takeUnless { '=' in it }
        val args = if (fingerprint == null) afterAddress else afterAddress.drop(1)

        val transport = name?.lowercase()?.let { if (it in MEEK_NAMES) Transport.MEEK.id else it } ?: guessTransport(args)
        return BridgeParts(transport, address?.let(Endpoint::parse), fingerprint, withDefaults(transport, args))
    }

    /** Removes a label at the end, as in `... iat-mode=0 - My bridge`. */
    private fun withoutAlias(tokens: List<String>): List<String> {
        val mark = tokens.lastIndexOf(ALIAS_MARK)
        val isAlias = mark > 0 && tokens.drop(mark).none { '=' in it || ':' in it }
        return if (isAlias) tokens.take(mark) else tokens
    }

    /** For lines that were copied without their first word. A webtunnel line may have `cert=` too, so it comes first. */
    private fun guessTransport(args: List<String>): String {
        val keys = args.mapTo(HashSet()) { it.substringBefore('=') }
        return when {
            "url" in keys && "ver" in keys -> Transport.WEBTUNNEL.id
            "cert" in keys -> Transport.OBFS4.id
            "ice" in keys || "fronts" in keys -> Transport.SNOWFLAKE.id
            else -> PLAIN
        }
    }

    /** lyrebird refuses an obfs4 line without `iat-mode`, and 0 is what nearly every bridge uses. */
    private fun withDefaults(transport: String, args: List<String>): List<String> {
        val lacksIatMode = transport == Transport.OBFS4.id && args.none { it.startsWith("iat-mode=") }
        return if (lacksIatMode) args + "iat-mode=0" else args
    }

    private fun decodeHtml(text: String): String = HTML_ENTITY.replace(text) { match ->
        val (decimal, hex, name) = match.destructured
        val codePoint = decimal.toIntOrNull() ?: hex.toIntOrNull(radix = 16)
        when {
            codePoint == null -> HTML_NAMES[name] ?: match.value
            Character.isValidCodePoint(codePoint) -> String(Character.toChars(codePoint))
            else -> match.value
        }
    }
}
