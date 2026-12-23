package io.github.center2055.onionhop.core.tor

/** The words of a control port line, with KEY=value and KEY="quoted value" taken apart. */
data class ControlWords(val plain: List<String>, val named: Map<String, String>)

object ControlText {
    /** [value] as a quoted string for a command such as SETCONF. */
    fun quote(value: String): String {
        require(value.none(Char::isISOControl)) { "A control character in a command" }
        return "\"" + value.replace("\\", "\\\\").replace("\"", "\\\"") + "\""
    }

    fun words(line: String): ControlWords {
        val plain = mutableListOf<String>()
        val named = LinkedHashMap<String, String>()
        WORD.findAll(line).forEach { match ->
            val (key, quoted, value) = match.destructured
            when {
                key.isEmpty() -> plain += match.value
                match.groups[2] != null -> named[key] = unescape(quoted)
                else -> named[key] = value
            }
        }
        return ControlWords(plain, named)
    }

    private fun unescape(text: String) = ESCAPE.replace(text) { match ->
        when (val escaped = match.groupValues[1]) {
            "n" -> "\n"
            "r" -> "\r"
            "t" -> "\t"
            else -> if (escaped[0].isDigit()) escaped.toInt(8).toChar().toString() else escaped
        }
    }

    private val WORD = Regex("""([A-Za-z][A-Za-z0-9_]*)=(?:"((?:[^"\\]|\\.)*)"|(\S*))|\S+""")
    private val ESCAPE = Regex("""\\([0-7]{1,3}|.)""")
}
