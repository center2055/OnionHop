package io.github.center2055.onionhop.core.bridge

import java.net.InetAddress

private const val IPV4_PARTS = 4
private const val IPV6_GROUPS = 8
private const val HEX = 16

/**
 * Reads a literal IPv4 or IPv6 address (without brackets), or returns null.
 * `InetAddress.getByName` is not used because it asks the DNS server when the text is a host name.
 */
fun parseIpLiteral(text: String): InetAddress? {
    val bytes = if (':' in text) ipv6Bytes(text) else ipv4Bytes(text)
    return bytes?.let(InetAddress::getByAddress)
}

/**
 * False for local, private, reserved and documentation addresses. Probes must check this,
 * also after a DNS lookup, so that a hostile bridge list cannot scan the user's own network.
 */
fun InetAddress.isPublicInternet(): Boolean {
    if (isAnyLocalAddress || isLoopbackAddress || isLinkLocalAddress || isSiteLocalAddress || isMulticastAddress) return false
    val bytes = address.map { it.toInt() and 0xFF }
    return if (bytes.size == IPV4_PARTS) isPublicIpv4(bytes) else isPublicIpv6(bytes)
}

private fun isPublicIpv4(bytes: List<Int>): Boolean {
    val carrierNat = bytes[0] == 100 && bytes[1] in 64..127
    val reserved = bytes[0] == 0 || bytes[0] >= 224
    return !carrierNat && !reserved && bytes.take(3) !in DOCUMENTATION_NETS
}

private val DOCUMENTATION_NETS = setOf(listOf(192, 0, 2), listOf(198, 51, 100), listOf(203, 0, 113))

private fun isPublicIpv6(bytes: List<Int>): Boolean {
    val uniqueLocal = bytes[0] and 0xFE == 0xFC
    val documentation = bytes.take(4) == listOf(0x20, 0x01, 0x0D, 0xB8)
    return !uniqueLocal && !documentation
}

private fun ipv4Bytes(text: String): ByteArray? {
    val parts = text.split('.')
    if (parts.size != IPV4_PARTS) return null
    return ByteArray(IPV4_PARTS) { index ->
        val part = parts[index]
        // Tor refuses leading zeros, and other programs read them as octal.
        if (part.length !in 1..3 || !part.all(::isDigit) || (part.length > 1 && part[0] == '0')) return null
        part.toInt().takeIf { it <= 255 }?.toByte() ?: return null
    }
}

private fun ipv6Bytes(text: String): ByteArray? {
    val halves = withoutEmbeddedIpv4(text)?.split("::") ?: return null
    if (halves.size > 2) return null
    val head = ipv6Groups(halves[0]) ?: return null
    val tail = if (halves.size == 2) ipv6Groups(halves[1]) ?: return null else emptyList()
    val missing = IPV6_GROUPS - head.size - tail.size
    if (if (halves.size == 2) missing < 1 else missing != 0) return null
    return (head + List(missing) { 0 } + tail)
        .flatMap { listOf((it shr 8).toByte(), it.toByte()) }
        .toByteArray()
}

/** Turns the form `::ffff:1.2.3.4` into `::ffff:102:304`. */
private fun withoutEmbeddedIpv4(text: String): String? {
    val last = text.substringAfterLast(':')
    if ('.' !in last) return text
    val (a, b, c, d) = ipv4Bytes(last)?.map { it.toInt() and 0xFF } ?: return null
    return text.removeSuffix(last) + "${(a * 256 + b).toString(HEX)}:${(c * 256 + d).toString(HEX)}"
}

private fun ipv6Groups(text: String): List<Int>? {
    if (text.isEmpty()) return emptyList()
    return text.split(':').map { group ->
        if (group.length !in 1..4 || !group.all(::isHexDigit)) return null
        group.toInt(HEX)
    }
}

internal fun isDigit(char: Char): Boolean = char in '0'..'9'

internal fun isHexDigit(char: Char): Boolean = isDigit(char) || char in 'a'..'f' || char in 'A'..'F'
