package io.github.center2055.onionhop.core.bridge

import org.junit.Assert.assertEquals
import org.junit.Test

class BridgeTextTest {
    @Test
    fun `gives one result per line`() {
        val good = obfs4("1.2.3.4:443")
        val lines = checkPastedText("\uFEFF# my bridges\r\n\r\n  $good\r\nSocksPort 0.0.0.0:9050\n\u200E\nHello")
        assertEquals(listOf(good, "SocksPort 0.0.0.0:9050", "Hello"), lines.map { it.text })
        assertEquals(
            listOf(
                BridgeCheck.Valid(valid(good)),
                BridgeCheck.Invalid(BridgeProblem.UNKNOWN_TRANSPORT),
                BridgeCheck.Invalid(BridgeProblem.NOT_A_BRIDGE),
            ),
            lines.map { it.check },
        )
    }

    @Test
    fun `splits at every kind of line break`() {
        val good = obfs4("1.2.3.4:443")
        for (lineBreak in listOf("\n", "\r", "\r\n", "\u000B", "\u000C", "\u0085", "\u2028", "\u2029")) {
            val checks = checkPastedText("$good${lineBreak}SocksPort 0.0.0.0:9050").map { it.check }
            assertEquals(listOf(BridgeCheck.Valid(valid(good)), BridgeCheck.Invalid(BridgeProblem.UNKNOWN_TRANSPORT)), checks)
        }
    }

    @Test
    fun `reads the same webtunnel bridge once`() {
        val text = listOf(
            webtunnel("[2001:db8::1]:443", "https://a.example/x"),
            webtunnel("[2001:db8::2]:443", "https://a.example/x", FINGERPRINT.lowercase()).replace("0.0.3", "0.0.5"),
            webtunnel("[2001:db8::3]:443", "https://b.example/x"),
            obfs4("1.2.3.4:443"),
            obfs4("1.2.3.4:443"),
        ).joinToString("\n")
        assertEquals(listOf("2001:db8::1", "2001:db8::3", "1.2.3.4"), readBridgeList(text).map { it.host })
    }

    @Test
    fun `finds the bridges that are new`() {
        val known = listOf(valid(webtunnel("[2001:db8::1]:443", "https://a.example/x")), valid(obfs4("1.2.3.4:443")))
        val lines = readBridgeList(
            listOf(
                webtunnel("[2001:db8::2]:443", "https://a.example/x"),
                webtunnel("[2001:db8::1]:443", "https://b.example/x"),
                obfs4("1.2.3.4:443"),
                obfs4("1.2.3.5:443"),
            ).joinToString("\n"),
        )
        assertEquals(listOf(lines[1], lines[3]), lines.without(known))
    }
}
