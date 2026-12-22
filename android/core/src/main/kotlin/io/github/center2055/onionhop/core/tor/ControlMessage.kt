package io.github.center2055.onionhop.core.tor

import java.io.IOException

/** One complete answer or event from Tor's control port. */
data class ControlMessage(val status: Int, val parts: List<Part>) {
    /** One line of the message, with the lines that follow it when Tor sends a block. */
    data class Part(val text: String, val data: List<String>? = null)

    val isEvent get() = status in 600..699
    val isOk get() = status in 200..299

    /** The value of [key] in a GETINFO answer, or null if it is not there. */
    fun value(key: String): String? = parts.firstOrNull { it.text.startsWith("$key=") }
        ?.let { it.data?.joinToString("\n") ?: it.text.substring(key.length + 1) }
}

class ControlProtocolException(message: String) : IOException(message)

/** Puts the lines of the control connection, without their line ends, together to messages. */
class ControlMessageParser {
    private val parts = mutableListOf<ControlMessage.Part>()
    private var block: MutableList<String>? = null

    /** The message that [line] completes, or null if more lines belong to it. */
    fun feed(line: String): ControlMessage? {
        block?.let { lines ->
            if (line == ".") block = null else lines += line.removePrefix(".")
            return null
        }
        val status = line.take(STATUS_LENGTH).takeIf { it.length == STATUS_LENGTH && it.all(Char::isDigit) }?.toInt()
        val separator = line.getOrNull(STATUS_LENGTH)
        if (status == null || separator !in SEPARATORS) throw ControlProtocolException("Not a control port line")

        val text = line.substring(STATUS_LENGTH + 1)
        if (separator == '+') {
            block = mutableListOf<String>().also { parts += ControlMessage.Part(text, it) }
            return null
        }
        parts += ControlMessage.Part(text)
        if (separator == '-') return null
        return ControlMessage(status, parts.toList()).also { parts.clear() }
    }

    private companion object {
        const val STATUS_LENGTH = 3
        val SEPARATORS = setOf(' ', '-', '+')
    }
}
