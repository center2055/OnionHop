package io.github.center2055.onionhop.core.bridge

/** One quoted line and the comma behind it, which only the last one lacks. */
private val ENTRY = Regex(""" *(?:'([^']+)'|"([^"]+)") *(,|$)""")

/**
 * The lines in `['obfs4 ...', 'obfs4 ...']`. Tor's QR codes hold their bridges like this, so it is what any scanner app
 * copies. Null if [text] is anything else or damaged: then nobody can tell where a line was meant to end.
 */
internal fun bracketedLines(text: String): List<String>? {
    if (!text.startsWith('[') || !text.endsWith(']')) return null
    val inside = text.drop(1).dropLast(1)
    val entries = generateSequence(ENTRY.matchAt(inside, 0)) { entry ->
        if (entry.hasComma) ENTRY.matchAt(inside, entry.range.last + 1) else null
    }.toList()
    val isWhole = entries.isNotEmpty() && !entries.last().hasComma
    return if (isWhole) entries.map { it.groupValues[1] + it.groupValues[2] } else null
}

private val MatchResult.hasComma get() = groupValues[3].isNotEmpty()
