package io.github.center2055.onionhop.core.bridge

import io.github.center2055.onionhop.core.Transport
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
    fun `reads vanilla bridges between others`() {
        val lines = listOf(vanilla("1.2.3.4:9001"), obfs4("1.2.3.5:443"), vanilla("[2001:db8::1]:443"))
        assertEquals(lines, readBridgeList(lines.joinToString("\n")).map { it.raw })
        assertEquals(lines, readBridgeList(lines.joinToString("', '", "['", "']")).map { it.raw })
    }

    @Test
    fun `what is left of a torn line is no vanilla bridge`() {
        val whole = vanilla("5.6.7.8:9001")
        for (rest in listOf("cert=$CERT iat-mode=0", "url=https://a.example/x ver=0.0.3")) {
            val checks = checkPastedText("${vanilla("1.2.3.4:443")}\n\n$rest\n$whole").map { it.check }
            assertEquals(BridgeCheck.Invalid(BridgeProblem.ARGUMENT, Transport.VANILLA), checks.first())
            assertEquals(BridgeCheck.Valid(valid(whole)), checks.last())
        }
        assertEquals("other text says nothing", 1, readBridgeList("$whole\nhttps://example.org/?page=2").size)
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
