package io.github.center2055.onionhop.core.tor

private val VERSION = Regex("Tor version ([0-9]+(?:\\.[0-9]+)+(?:-[a-z0-9]+)*)")

/** The number in what Tor says about itself, such as `Tor version 0.4.9.18 (git-1a2b3c).` */
fun torVersionNumber(line: String): String? = VERSION.matchAt(line, 0)?.groupValues?.get(1)
