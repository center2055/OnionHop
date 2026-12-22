package io.github.center2055.onionhop.core.bridge

/** Tor passes the arguments in the user name and password of SOCKS5, 255 bytes each. One longer line stops Tor. */
const val MAX_ARGUMENT_BYTES = 2 * 255

/** Size of the `key=value` arguments the way Tor counts them: joined by `;`, with `\` and `;` escaped. */
fun torArgumentBytes(args: List<String>): Int =
    args.joinToString(";") { it.replace("\\", "\\\\").replace(";", "\\;") }
        .toByteArray(Charsets.UTF_8).size
