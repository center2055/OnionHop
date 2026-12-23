package io.github.center2055.onionhop.core.bridge

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class BridgeParserTest {
    private fun parse(line: String) = BridgeParser.split(BridgeParser.clean(line))

    private fun assertParsed(line: String, transport: String, host: String, port: Int) {
        val parts = parse(line)
        assertEquals(line, transport, parts.transport)
        assertEquals(line, Endpoint(host, port), parts.endpoint)
    }

    @Test
    fun `reads transport, address and port`() {
        assertParsed("Bridge obfs4 9.9.9.9:9001 FINGER cert=z", "obfs4", "9.9.9.9", 9001)
        assertParsed("webtunnel 5.6.7.8:443 FP url=https://x ver=0.0.1", "webtunnel", "5.6.7.8", 443)
        assertParsed("1.2.3.4:8080 FINGERPRINTONLY", "vanilla", "1.2.3.4", 8080)
        assertParsed("obfs4 [2001:db8::1]:443 FINGERPRINT cert=z iat-mode=0", "obfs4", "2001:db8::1", 443)
    }

    @Test
    fun `finds no address where there is none`() {
        for (line in listOf("", "   ", "# a comment", "snowflake fingerprint=x url=https://broker")) {
            assertNull(line, parse(line).endpoint)
        }
    }

    @Test
    fun `refuses host names and damaged addresses`() {
        val damaged = listOf(
            "example.com:443", "1.2.3.4", "1.2.3.4:", "1.2.3.4:0", "1.2.3.4:65536", "1.2.3.4:+443", "1.2.3.4:abc",
            "1.2.3:443", "1.2.3.256:443", "1.2.3.04:443", "1.2.3.4.5:443", "[1.2.3.4]:443", "2001:db8::1:443",
            "[2001:db8::1]", "[2001:db8::1::2]:443", "[2001:db8:1]:443", "[1:2:3:4:5:6:7:8::]:443", "[:::]:443",
            "[2001:db8::g]:443", "[fe80::1%25wlan0]:443", "[::1.2.3]:443",
        )
        for (address in damaged) assertNull(address, Endpoint.parse(address))
    }

    @Test
    fun `reads all forms of IPv6`() {
        for (host in listOf("::", "::1", "1::", "2001:db8:289b:84cd:4be3:77f1:1cdd:9cb1", "::ffff:1.2.3.4", "64:ff9b::1.2.3.4")) {
            assertEquals(Endpoint(host, 443), Endpoint.parse("[$host]:443"))
        }
    }

    @Test
    fun `decodes HTML entities once`() {
        assertEquals("cert=a+b", parse("obfs4 1.2.3.4:443 FP cert=a&#43;b iat-mode=0").args.first())
        assertEquals("cert=a+b", parse("obfs4 1.2.3.4:443 FP cert=a&#x2B;b iat-mode=0").args.first())
        assertEquals("url=https://x/?a=1&b=2", parse("webtunnel 1.2.3.4:443 FP url=https://x/?a=1&amp;b=2").args.first())
        assertEquals("url=https://x/&lt;y", parse("webtunnel 1.2.3.4:443 FP url=https://x/&amp;lt;y").args.first())
        assertEquals("k=&#9999999;&foo;", parse("obfs4 1.2.3.4:443 FP k=&#9999999;&foo; iat-mode=0").args.first())
    }

    @Test
    fun `ignores invisible characters, odd blanks, labels and punctuation`() {
        val expected = valid(obfs4("1.2.3.4:443"))
        val variants = listOf(
            "\uFEFF${obfs4("1.2.3.4:443")}",
            "\u200F\u202A${obfs4("1.2.3.4:443")}\u202C",
            "  bridge\t${obfs4("1.2.3.4:443").replace(" ", "\u00A0 ")}  ",
            "${obfs4("1.2.3.4:443")},",
            "${obfs4("1.2.3.4:443")} - My home bridge",
            obfs4("1.2.3.4:443").replace("obfs4", "OBFS4"),
        )
        for (line in variants) assertEquals(expected, valid(line))
    }

    @Test
    fun `guesses a missing transport`() {
        val withoutName = "1.2.3.4:443 FP"
        assertEquals("obfs4", parse("$withoutName cert=x iat-mode=0").transport)
        assertEquals("webtunnel", parse("$withoutName url=https://x ver=0.0.1 cert=x").transport)
        assertEquals("snowflake", parse("$withoutName ice=stun:x url=https://x").transport)
        assertEquals("snowflake", parse("$withoutName fronts=a,b url=https://x").transport)
        assertEquals("vanilla", parse("$withoutName url=https://x").transport)
    }

    @Test
    fun `uses the names Tor knows`() {
        for (name in listOf("meek", "meek-azure", "meek_lite")) assertEquals("meek_lite", parse("$name 1.2.3.4:80 url=x").transport)
    }
}
