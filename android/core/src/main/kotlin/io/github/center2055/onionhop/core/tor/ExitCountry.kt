package io.github.center2055.onionhop.core.tor

import java.util.TreeSet

/**
 * Whether Tor's list of relays has an exit in [country], two letters. Without one Tor gets stuck at about 50 % and
 * does not say why. [relayList] is the consensus file that Tor keeps, [geoIp] the file it finds countries with.
 */
fun hasExitIn(country: String, relayList: Sequence<String>, geoIp: Sequence<String>): Boolean {
    val exits = exitAddresses(relayList)
    // Every real list has exits, so this one cannot be read, and that is not the fault of the country.
    if (exits.isEmpty()) return true
    val ending = ",${country.uppercase()}"
    return geoIp.filter { it.endsWith(ending) }.any { line ->
        val (first, last) = line.split(',').map { it.toLongOrNull() }
        first != null && last != null && exits.ceiling(first)?.let { it <= last } == true
    }
}

/** An `r` line holds the address of a relay, and the `s` line after it what the relay is good for. */
private fun exitAddresses(relayList: Sequence<String>): TreeSet<Long> {
    val exits = TreeSet<Long>()
    var address: Long? = null
    for (line in relayList) {
        if (line.startsWith("r ")) {
            address = ipv4Number(line.split(' ').getOrNull(ADDRESS_WORD).orEmpty())
        } else if (line.startsWith("s ")) {
            val flags = line.split(' ')
            if ("Exit" in flags && "BadExit" !in flags) address?.let(exits::add)
        }
    }
    return exits
}

private fun ipv4Number(address: String): Long? {
    val bytes = address.split('.').map { it.toLongOrNull() ?: return null }
    return bytes.takeIf { it.size == IPV4_BYTES }?.fold(0L) { number, byte -> number * 256 + byte }
}

/** r nickname identity date time address orport dirport */
private const val ADDRESS_WORD = 5
private const val IPV4_BYTES = 4
