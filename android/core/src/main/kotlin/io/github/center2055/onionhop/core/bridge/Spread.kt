package io.github.center2055.onionhop.core.bridge

import io.github.center2055.onionhop.core.BridgeLine
import kotlin.random.Random

private const val MAX_SPREAD_LINES = 60

/**
 * A random choice in which no two bridges share a network or a website, so that blocking one of those costs one line
 * only. Follows the rules of `scripts/snapshot-bridges.py`.
 */
internal fun List<BridgeLine>.spreadOut(random: Random): List<BridgeLine> =
    shuffled(random).distinctBy(::neighbourhood).take(MAX_SPREAD_LINES)

/** The website of a webtunnel bridge, else the first half of an IPv4 address or a whole IPv6 address. */
private fun neighbourhood(line: BridgeLine): String =
    line.args["url"]?.let(::webHost)?.lowercase() ?: line.host.split('.').take(2).joinToString(".")
