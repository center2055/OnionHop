package io.github.center2055.onionhop.core.tor

/** Why Tor ended before it could be used, read from what it printed. */
enum class TorExitCause {
    PORT_IN_USE, CONFIG_REFUSED, WRONG_BINARY, OTHER;

    companion object {
        // Loopback and the LAN bind of the public proxy listeners, both in Linux's wording.
        private val PORT_TEXT = Regex("""Could not bind to (?:\[[0-9A-Fa-f:]+\]|[^\s:]+):(\d+): Address already in use""")
        private val WRONG_BINARY_TEXT = Regex("CANNOT LINK EXECUTABLE|Exec format error|not executable|bad ELF")
        private const val CONFIG_TEXT = "Reading config failed"

        fun of(output: List<String>): TorExitCause = when {
            // Tor also calls a taken port a config error, so this comes first.
            portInUse(output) != null -> PORT_IN_USE
            output.any(WRONG_BINARY_TEXT::containsMatchIn) -> WRONG_BINARY
            output.any { CONFIG_TEXT in it } -> CONFIG_REFUSED
            else -> OTHER
        }

        /** The port that Tor could not bind, when its output names one. */
        fun portInUse(output: List<String>): Int? =
            output.firstNotNullOfOrNull { PORT_TEXT.find(it)?.groupValues?.get(1)?.toIntOrNull() }
    }
}
