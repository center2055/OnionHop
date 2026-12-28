package io.github.center2055.onionhop.connect

import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.core.bridge.readBridgeList

private const val FINGERPRINT = "0123456789ABCDEF0123456789ABCDEF01234567"
private val CERT = "a+/0Z".repeat(14)

/** Bridges that differ in [number]. Their addresses are public, because the app refuses all others. */
fun obfs4(number: Int): BridgeLine = bridge("obfs4 1.$number.3.4:443 $FINGERPRINT cert=$CERT iat-mode=0")

fun webtunnel(number: Int): BridgeLine =
    bridge("webtunnel 192.0.2.$number:443 $FINGERPRINT url=https://web$number.example/x ver=0.0.3")

fun vanilla(number: Int): BridgeLine = bridge("2.$number.3.4:9001 $FINGERPRINT")

fun snowflake(vararg fronts: String): BridgeLine =
    bridge("snowflake 192.0.2.3:80 $FINGERPRINT url=https://broker.example/ fronts=${fronts.joinToString(",")}")

fun overAmpCache(): BridgeLine = bridge(
    "snowflake 192.0.2.3:80 $FINGERPRINT url=https://broker.example/ ampcache=https://cache.example/ front=front.example",
)

private fun bridge(line: String): BridgeLine = readBridgeList(line).single()

/** An answer of Tor's bridge service, or one country of its map. */
fun settingsJson(vararg lines: BridgeLine): String = lines.groupBy { it.transport.id }.entries.joinToString(
    prefix = """{"settings":[""", postfix = "]}",
) { (type, same) ->
    """{"bridges":{"type":"$type","bridge_strings":[${same.joinToString { "\"${it.raw}\"" }}]}}"""
}

fun mapJson(country: String, vararg lines: BridgeLine): String = """{"$country":${settingsJson(*lines)}}"""

fun List<BridgeLine>.asText(): String = joinToString("\n") { it.raw }
