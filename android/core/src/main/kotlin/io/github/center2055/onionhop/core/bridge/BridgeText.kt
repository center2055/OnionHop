package io.github.center2055.onionhop.core.bridge

import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.core.Transport

private const val COMMENT = '#'

/** All characters that end a line in some program, including those of Unicode. */
private val LINE_BREAK = Regex("[\\n-\\r\\u0085\\u2028\\u2029]")

/** With room for the marks of a quoted e-mail. */
private val ARGUMENT_AT_START = Regex("^[^A-Za-z0-9]*[A-Za-z0-9_-]+=")
private val NAME_ALONE = Transport.entries.filter { it.isPluggable }.joinToString("|") { it.id }
    .let { names -> Regex("[^a-z0-9]*(bridge[^a-z0-9]+)?($names)[^a-z0-9]*") }

/** One line of pasted text, as the user sees it, and what became of it. */
data class PastedLine(val text: String, val check: BridgeCheck)

/** Checks text with one bridge per line, or with the list from a QR code of Tor. Blank lines and comments are left out. */
fun checkPastedText(text: String): List<PastedLine> = text.split(LINE_BREAK)
    .map(::trimmed)
    .flatMap { line -> bracketedLines(line)?.map(::trimmed) ?: listOf(line) }
    .filter { it.isNotEmpty() && !it.startsWith(COMMENT) }
    .let { lines ->
        lines.mapIndexed { index, line ->
            PastedLine(line, checkLine(lines.getOrElse(index - 1) { "" }, line, lines.getOrElse(index + 1) { "" }))
        }
    }

/**
 * An e-mail may break a line behind its name or before its arguments. What is left then looks like a vanilla bridge,
 * but is none.
 */
private fun checkLine(previous: String, line: String, next: String): BridgeCheck {
    val check = BridgeValidator.check(line)
    val isTorn = check is BridgeCheck.Valid && check.line.transport == Transport.VANILLA &&
        (NAME_ALONE.matches(previous.lowercase()) || ARGUMENT_AT_START.containsMatchIn(next))
    return if (isTorn) BridgeCheck.Invalid(BridgeProblem.ARGUMENT, Transport.VANILLA) else check
}

private fun trimmed(line: String) = line.trim { it.isWhitespace() || it.category == CharCategory.FORMAT }

/** Reads a bridge list from the assets, a download or the user. Unusable lines are left out and each bridge comes once. */
fun readBridgeList(text: String): List<BridgeLine> = checkPastedText(text)
    .mapNotNull { (it.check as? BridgeCheck.Valid)?.line }
    .distinctBy(::bridgeIdentity)

/** The lines whose bridge is not in [known]. */
fun List<BridgeLine>.without(known: Collection<BridgeLine>): List<BridgeLine> {
    val identities = known.mapTo(HashSet(), ::bridgeIdentity)
    return filter { bridgeIdentity(it) !in identities }
}

/** Lists repeat a webtunnel bridge with other made-up addresses and other `ver=` values. */
internal fun bridgeIdentity(line: BridgeLine): String =
    if (line.transport == Transport.WEBTUNNEL) "${line.fingerprint?.uppercase()} ${line.args["url"]}" else line.raw
