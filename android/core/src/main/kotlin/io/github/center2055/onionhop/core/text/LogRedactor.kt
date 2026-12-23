package io.github.center2055.onionhop.core.text

/**
 * Takes everything out of a log line that could hurt someone when the log is shared: addresses, bridges and the
 * websites people visit. People post these logs in public, and censors read them there to find bridges.
 *
 * It rather hides too much: version numbers, file names and exception names stay, unknown names with a dot do not.
 */
object LogRedactor {
    private const val IP = "[ip]"
    private const val HOST = "[host]"
    private const val ONION = "[onion]"
    private const val RELAY = "[relay]"
    private const val HIDDEN = "[hidden]"

    // Android's regex engine is stricter than the one of the JVM: a closing bracket always needs its backslash.
    private const val IPV4_PATTERN = """\d{1,3}(?:\.\d{1,3}){3}"""

    private val bridgeArgument = Regex(
        "(?<![\\w-])(cert|cert-domain|url|addr|servername|sni-imitation|fronts?|ampcache|sqsqueue|sqscreds|ice|" +
            "fingerprint|node-id|public-key|targets)=(?:\"[^\"]*\"|\\S+)",
    )
    private val bridgeDescriptor = Regex("bridge descriptor '[^']*'")
    private val serverName = Regex("""(SNI: ?)\S+""")
    private val url = Regex("""\b(https?|wss?)://([^\s/"'<>]+)[^\s"'<>]*""")
    private val onion = Regex("""(?:[\w-]+\.)*[a-z2-7]{16,56}\.onion\b|\b[a-z2-7]{56}\b""", RegexOption.IGNORE_CASE)

    /** $FINGERPRINT~nickname [ed25519 key], where everything but the fingerprint may be missing. */
    private val relay = Regex("""\$?\b[0-9A-Fa-f]{40,}\b(?:[~=]\w{1,19})?(?: \[[A-Za-z0-9+/]{43}\])?""")
    private val ipv6 = Regex(
        """\[?(?<![\w:.])((?:[0-9A-Fa-f]{0,4}:){2,7}(?:$IPV4_PATTERN|[0-9A-Fa-f]{0,4}))(?![\w:])""" +
            """(?:%\w+)?(?:\](?::\d{1,5})?)?""",
    )
    private val ipv4 = Regex("""(?<![\w.])($IPV4_PATTERN)(?!\w|\.\d)(?::\d{1,5})?""")
    private val hostName = Regex(
        """(?<![\p{L}\p{N}_.-])(?:[\p{L}\p{N}_](?:[\p{L}\p{N}_-]*[\p{L}\p{N}_])?\.)+""" +
            """(\p{L}[\p{L}\p{N}-]*[\p{L}\p{N}])(?![\p{L}\p{N}_-])""",
    )

    private const val IPV6_COLONS = 7
    private val localIpv6 = setOf("::", "::1")

    private const val OWN_PACKAGE = "io.github.center2055.onionhop"
    private const val PUBLIC_DOMAIN = "torproject.org"
    private val fileEndings = setOf("so", "tmp", "lock", "txt", "log", "json", "yml", "new", "kt", "java")
    private val className = Regex("[a-z][A-Z]|[A-Z]{2}[a-z]")

    fun redact(text: String): String = text
        .replace(bridgeArgument) { "${it.groupValues[1]}=$HIDDEN" }
        .replace(bridgeDescriptor, "bridge descriptor $HIDDEN")
        .replace(serverName) { it.groupValues[1] + HOST }
        .replace(url) { if (isPublic(it.groupValues[2])) it.value else "${it.groupValues[1]}://$HOST" }
        .replace(onion, ONION)
        .replace(relay, RELAY)
        .replace(ipv6) { if (isIpv6(it.groupValues[1])) IP else it.value }
        .replace(ipv4) { if (isHarmless(it.groupValues[1])) it.value else IP }
        .replace(hostName) { if (isPublic(it.value) || isCode(it.value, it.groupValues[1])) it.value else HOST }

    /** Tells an address from a time of day, which has colons too. */
    private fun isIpv6(text: String) =
        text !in localIpv6 && ("::" in text || text.count { it == ':' } == IPV6_COLONS || '.' in text)

    /** The phone itself, and Tor's version number, which looks like an address in 0.0.0.0/8. */
    private fun isHarmless(ipv4: String) = ipv4.startsWith("127.") || ipv4.startsWith("0.")

    private fun isPublic(host: String) = host == PUBLIC_DOMAIN || host.endsWith(".$PUBLIC_DOMAIN")

    private fun isCode(name: String, lastLabel: String) =
        name.startsWith(OWN_PACKAGE) || lastLabel in fileEndings || className.containsMatchIn(lastLabel)
}
