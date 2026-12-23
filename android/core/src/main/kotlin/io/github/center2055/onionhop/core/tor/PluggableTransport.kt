package io.github.center2055.onionhop.core.tor

/** What a managed transport prints while it starts (pt-spec, section 3.3). */
sealed interface PtMessage {
    /** [transport] listens for SOCKS5 on this port of 127.0.0.1. */
    data class Listening(val transport: String, val port: Int) : PtMessage
    data object Ready : PtMessage
    data class Failed(val text: String) : PtMessage

    companion object {
        private val LISTENING = Regex("""CMETHOD (\S+) socks5 127\.0\.0\.1:(\d{1,5})""")
        private val FAILED = Regex("(?:VERSION|ENV|CMETHOD|PROXY)-ERROR .*")

        /** Null for lines that say nothing about the start. */
        fun parse(line: String): PtMessage? = when {
            line == "CMETHODS DONE" -> Ready
            FAILED.matches(line) -> Failed(line)
            else -> LISTENING.matchEntire(line)?.let { Listening(it.groupValues[1], it.groupValues[2].toInt()) }
        }
    }
}

/** The arguments of a bridge line as a transport expects them: in the user name and password of SOCKS5. */
class PtCredentials(val username: ByteArray, val password: ByteArray) {
    companion object {
        private const val MAX_FIELD_BYTES = 255
        private val NO_PASSWORD = byteArrayOf(0)

        fun of(arguments: Map<String, String>): PtCredentials {
            val all = arguments.entries
                .joinToString(";") { (key, value) -> "${escape(key)}=${escape(value)}" }
                .toByteArray()
            require(all.isNotEmpty() && all.size <= 2 * MAX_FIELD_BYTES) { "${all.size} bytes of transport arguments" }
            if (all.size <= MAX_FIELD_BYTES) return PtCredentials(all, NO_PASSWORD)
            return PtCredentials(all.copyOf(MAX_FIELD_BYTES), all.copyOfRange(MAX_FIELD_BYTES, all.size))
        }

        private fun escape(text: String) = text.replace("\\", "\\\\").replace("=", "\\=").replace(";", "\\;")
    }
}
