package io.github.center2055.onionhop.core.bridge

import io.github.center2055.onionhop.core.BridgeLine
import java.io.File
import org.junit.Assert.assertEquals

const val FINGERPRINT = "0123456789ABCDEF0123456789ABCDEF01234567"
const val SNOWFLAKE_FINGERPRINT = "2B280B23E1107BB62ABFC40DDCC8824814F80A72"
val CERT = "a+/0Z".repeat(14)

fun asset(name: String): String = File(System.getProperty("bridgeAssets"), name).readText()

fun obfs4(address: String) = "obfs4 $address $FINGERPRINT cert=$CERT iat-mode=0"

fun webtunnel(address: String, url: String, fingerprint: String = FINGERPRINT) =
    "webtunnel $address $fingerprint url=$url ver=0.0.3"

fun vanilla(address: String) = "$address $FINGERPRINT"

fun snowflake(args: String) = "snowflake 192.0.2.3:80 $SNOWFLAKE_FINGERPRINT $args"

fun valid(line: String): BridgeLine = when (val check = BridgeValidator.check(line)) {
    is BridgeCheck.Valid -> check.line
    is BridgeCheck.Invalid -> throw AssertionError("${check.problem}: $line")
}

fun assertProblem(expected: BridgeProblem, line: String) =
    assertEquals(line, expected, (BridgeValidator.check(line) as? BridgeCheck.Invalid)?.problem)
