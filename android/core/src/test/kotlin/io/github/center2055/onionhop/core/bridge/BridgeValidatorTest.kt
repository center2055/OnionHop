package io.github.center2055.onionhop.core.bridge

import io.github.center2055.onionhop.core.Transport
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class BridgeValidatorTest {
    @Test
    fun `keeps a good line as it is`() {
        val text = obfs4("37.218.245.14:38224")
        val line = valid("Bridge $text")
        assertEquals(text, line.raw)
        assertEquals(Transport.OBFS4, line.transport)
        assertEquals("37.218.245.14" to 38224, line.host to line.port)
        assertEquals(FINGERPRINT, line.fingerprint)
        assertEquals(mapOf("cert" to CERT, "iat-mode" to "0"), line.args)
    }

    @Test
    fun `accepts IPv6 and writes the brackets back`() {
        val text = obfs4("[2a01:4f8::1]:443")
        assertEquals(text, valid(text).raw)
        assertEquals("2a01:4f8::1", valid(text).host)
    }

    @Test
    fun `accepts sni-imitation before url`() {
        val text = "webtunnel [2001:db8:289b:84cd:4be3:77f1:1cdd:9cb1]:443 D71C8E9C2180D2F35DEBF4A39BFCA6972F076D1C " +
            "sni-imitation=yandex.ru,google.com url=https://example.org/p ver=0.0.3"
        assertEquals(text, valid(text).raw)
        assertEquals("yandex.ru,google.com", valid(text).args["sni-imitation"])
    }

    @Test
    fun `checks the obfs4 keys`() {
        val start = "obfs4 92.63.169.52:4444 6E51423BA6693C627F12CBA99951B05123CBFE76"
        assertEquals("$start cert=$CERT iat-mode=0", valid("$start cert=$CERT").raw)
        assertProblem(BridgeProblem.CERT, start)
        assertProblem(BridgeProblem.CERT, "$start iat-mode=0")
        assertProblem(BridgeProblem.CERT, "$start cert=abc123DEF iat-mode=0")
        assertProblem(BridgeProblem.CERT, "$start cert=$CERT iat-mode=3")
        assertProblem(BridgeProblem.ADDRESS, "obfs4 92.63.169.52:port $FINGERPRINT cert=$CERT iat-mode=0")
    }

    @Test
    fun `needs a fingerprint except for meek`() {
        assertProblem(BridgeProblem.FINGERPRINT, "obfs4 1.2.3.4:443 cert=$CERT iat-mode=0")
        assertProblem(BridgeProblem.FINGERPRINT, "obfs4 1.2.3.4:443 FINGER cert=$CERT iat-mode=0")
        assertProblem(BridgeProblem.FINGERPRINT, "obfs4 1.2.3.4:443 ${FINGERPRINT.dropLast(1)}G cert=$CERT iat-mode=0")
        assertEquals(null, valid("meek_lite 192.0.2.20:80 url=https://cdn.example.org front=a.example").fingerprint)
    }

    @Test
    fun `needs a usable webtunnel url`() {
        for (url in listOf("", "example.org/path", "ftp://example.org/", "https://", "https:///path", "https://exa|mple.org/")) {
            val problem = if (url.isEmpty()) BridgeProblem.ARGUMENT else BridgeProblem.URL
            assertProblem(problem, "webtunnel 1.2.3.4:443 $FINGERPRINT url=$url")
        }
        assertProblem(BridgeProblem.URL, "webtunnel 1.2.3.4:443 $FINGERPRINT ver=0.0.3")
    }

    @Test
    fun `needs exactly one snowflake rendezvous`() {
        val queue = "sqsqueue=https://sqs.us-east-2.amazonaws.com/4903/snowflake-broker"
        val broker = "url=https://1098762253.rsc.cdn77.org"
        valid(snowflake("$queue sqscreds=x"))
        valid(snowflake("$broker front=a.example,b.example"))
        valid(snowflake("$broker ampcache=https://cdn.ampproject.org/"))

        assertProblem(BridgeProblem.RENDEZVOUS, snowflake("ice=stun:a.example:3478"))
        assertProblem(BridgeProblem.RENDEZVOUS, snowflake("ampcache=https://cdn.ampproject.org/"))
        assertProblem(BridgeProblem.RENDEZVOUS, snowflake(queue))
        assertProblem(BridgeProblem.RENDEZVOUS, snowflake("$queue sqscreds=x $broker"))
        assertProblem(BridgeProblem.RENDEZVOUS, snowflake("$queue sqscreds=x ampcache=https://cdn.ampproject.org/"))
        assertProblem(BridgeProblem.RENDEZVOUS, snowflake("sqsqueue=https://queue.example.org/1 sqscreds=x"))
        assertProblem(BridgeProblem.RENDEZVOUS, snowflake("$broker fronts=a.example,,b.example"))
    }

    @Test
    fun `checks meek targets`() {
        val start = "meek_lite 192.0.2.20:80"
        valid("$start targets=https://a.example|f1.example+f2.example,https://b.example|f3.example")
        assertProblem(BridgeProblem.URL, start)
        assertProblem(BridgeProblem.URL, "$start targets=https://a.example")
        assertProblem(BridgeProblem.URL, "$start targets=https://a.example|")
        assertProblem(BridgeProblem.URL, "$start url=https://a.example front=f1.example,f2.example")
    }

    @Test
    fun `reads vanilla bridges and writes them without a name, as Tor wants them`() {
        val text = "1.2.3.4:9001 $FINGERPRINT"
        for (start in listOf("", "Bridge ", "vanilla ", "Bridge Vanilla ")) {
            val line = valid(start + text)
            assertEquals(text, line.raw)
            assertEquals(Transport.VANILLA, line.transport)
            assertEquals("1.2.3.4" to 9001, line.host to line.port)
            assertEquals(FINGERPRINT, line.fingerprint)
        }
        assertEquals("[2001:db8::1]:443 $FINGERPRINT", valid("vanilla [2001:db8::1]:443 $FINGERPRINT - my relay").raw)
    }

    @Test
    fun `a line that lost its name does not become a vanilla bridge`() {
        val start = "1.2.3.4:443 $FINGERPRINT"
        assertEquals(obfs4("1.2.3.4:443"), valid("$start cert=$CERT").raw)
        assertEquals(Transport.WEBTUNNEL, valid("$start url=https://example.org/p ver=0.0.3").transport)
        assertEquals(Transport.SNOWFLAKE, valid("$start url=https://broker.example fronts=a.example").transport)
        for (argument in listOf("url=https://example.org/p", "iat-mode=0", "front=a.example", "sni-imitation=example.org")) {
            assertProblem(BridgeProblem.ARGUMENT, "$start $argument")
            assertProblem(BridgeProblem.ARGUMENT, "vanilla $start $argument")
        }
        assertProblem(BridgeProblem.CERT, "$start cert=abc")
        assertProblem(BridgeProblem.ARGUMENT, "vanilla $start cert=$CERT iat-mode=0")
    }

    @Test
    fun `rubbish with an address in it is no vanilla bridge`() {
        for (text in listOf("1.2.3.4:443", "1.2.3.4:443 is my bridge", "1.2.3.4:443 ${FINGERPRINT.dropLast(1)}")) {
            assertProblem(BridgeProblem.FINGERPRINT, text)
        }
        for (text in listOf("1.2.3.4:443 $FINGERPRINT Running Valid", "1.2.3.4:443 $FINGERPRINT 5.6.7.8:443 $FINGERPRINT")) {
            assertProblem(BridgeProblem.ARGUMENT, text)
        }
        for (text in listOf("https://example.org/", "13:45 Bridges", "url=https://example.org/p ver=0.0.3", "vanilla", "vanilla ice")) {
            assertTrue(text, BridgeValidator.check(text) is BridgeCheck.Invalid)
        }
        assertProblem(BridgeProblem.NOT_A_BRIDGE, "https://example.org/")
        assertProblem(BridgeProblem.NOT_A_BRIDGE, "vanilla ice")
        assertProblem(BridgeProblem.ADDRESS, "1.2.3:443 $FINGERPRINT")
        assertProblem(BridgeProblem.ADDRESS, "example.org:443 $FINGERPRINT")
        assertProblem(BridgeProblem.UNKNOWN_TRANSPORT, "Exit 1.2.3.4:443 $FINGERPRINT")
    }

    @Test
    fun `names what is not usable at all`() {
        assertProblem(BridgeProblem.NOT_A_BRIDGE, "")
        assertProblem(BridgeProblem.NOT_A_BRIDGE, "Here are your bridges:")
        assertProblem(BridgeProblem.UNKNOWN_TRANSPORT, "conjure 192.0.2.3:80 $FINGERPRINT url=https://example.org")
        assertProblem(BridgeProblem.UNKNOWN_TRANSPORT, "direct 1.2.3.4:80 $FINGERPRINT")
    }

    @Test
    fun `cannot be used to add a torrc option`() {
        val line = obfs4("1.2.3.4:443")
        val option = "SocksPort 0.0.0.0:9050"
        for (lineBreak in listOf("\n", "\r", "\r\n", "\u000B", "\u000C", "\u0085", "&#10;", "&#x0D;", "\u0000")) {
            assertProblem(BridgeProblem.FORBIDDEN_CHARACTER, "$line$lineBreak$option")
        }
        assertProblem(BridgeProblem.ARGUMENT, "$line\u2028$option")
        assertProblem(BridgeProblem.ARGUMENT, "$line $option")
        assertProblem(BridgeProblem.UNKNOWN_TRANSPORT, option)
        assertProblem(BridgeProblem.UNKNOWN_TRANSPORT, "Bridge $option")
        assertProblem(BridgeProblem.NOT_A_BRIDGE, "ClientTransportPlugin obfs4 exec /bin/sh")
    }

    @Test
    fun `rejects characters with a meaning in a torrc`() {
        val start = webtunnel("1.2.3.4:443", "https://example.org/p")
        for (argument in listOf("k=v\\", "k=a\\b", "k=a#b", "k=\"a\"", "k=\u00FC", "k=a\u007F")) {
            assertProblem(BridgeProblem.FORBIDDEN_CHARACTER, "$start $argument")
        }
        for (argument in listOf("novalue", "k=", "=v", "ver=0.0.4")) assertProblem(BridgeProblem.ARGUMENT, "$start $argument")
    }

    @Test
    fun `counts argument bytes like Tor`() {
        fun bytes(line: String) = torArgumentBytes(line.split(' ').filter { '=' in it })
        assertEquals(19, bytes("obfs4 192.0.2.1:443 $FINGERPRINT cert=abc iat-mode=0"))
        assertEquals("k=a\\;b;x=c\\\\d".length, bytes("obfs4 192.0.2.1:443 k=a;b x=c\\d"))
        assertEquals(0, bytes("192.0.2.1:443 $FINGERPRINT"))
        assertEquals(86, bytes(obfs4("192.0.2.1:443")))
    }

    @Test
    fun `accepts 510 argument bytes and not one more`() {
        val url = "https://example.org/"
        val rest = MAX_ARGUMENT_BYTES - "url=$url;ver=0.0.3".length
        assertTrue(BridgeValidator.check(webtunnel("1.2.3.4:443", url + "a".repeat(rest))) is BridgeCheck.Valid)
        assertProblem(BridgeProblem.TOO_LONG, webtunnel("1.2.3.4:443", url + "a".repeat(rest + 1)))
        assertProblem(BridgeProblem.TOO_LONG, webtunnel("1.2.3.4:443", url + "a".repeat(rest - 1) + ";"))
    }

    @Test
    fun `leaves out a line that is too long and keeps the others`() {
        val fronts = (1..60).joinToString(",") { "front$it.example.com" }
        val tooLong = snowflake("url=https://1098762253.rsc.cdn77.org fronts=$fronts")
        assertEquals(
            BridgeCheck.Invalid(BridgeProblem.TOO_LONG, Transport.SNOWFLAKE),
            BridgeValidator.check(tooLong),
        )
        assertEquals(listOf(valid(obfs4("1.2.3.4:443"))), readBridgeList("$tooLong\n${obfs4("1.2.3.4:443")}"))
    }

    @Test
    fun `knows which addresses must not be probed`() {
        fun isPublic(host: String) = parseIpLiteral(host)!!.isPublicInternet()
        val local = listOf(
            "127.0.0.1", "10.1.2.3", "192.168.1.5", "172.16.0.1", "172.31.255.255", "169.254.10.10", "100.64.0.1",
            "0.0.0.0", "224.0.0.1", "::1", "fe80::1", "fc00::1", "::ffff:192.168.1.5",
        )
        val placeholders = listOf("2001:db8:1d30:ff54:bba:de27:3861:ff8c", "2001:0DB8::1", "192.0.2.7", "198.51.100.1", "203.0.113.9", "::")
        for (host in local + placeholders) assertFalse(host, isPublic(host))
        for (host in listOf("8.8.8.8", "1.2.3.4", "172.32.0.1", "100.128.0.1", "2001:67c:289c::9")) assertTrue(host, isPublic(host))
    }
}
