package io.github.center2055.onionhop.core.text

import io.github.center2055.onionhop.core.text.LogRedactor.redact
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Test

class LogRedactorTest {
    private val fingerprint = "0123456789ABCDEF0123456789ABCDEF01234567"
    private val onion = "2gzyxa5ihm7nsggfxnu52rck2vv4rvmdlkiu3zzui5du4xyclen53wid"

    private fun stays(line: String) = assertEquals(line, redact(line))

    @Test fun `an obfs4 bridge line keeps only its transport`() = assertEquals(
        "Bridge obfs4 [ip] [relay] cert=[hidden] iat-mode=0",
        redact("Bridge obfs4 192.0.2.1:443 $fingerprint cert=abc+/D iat-mode=0"),
    )

    @Test fun `a webtunnel line loses address, url and names`() = assertEquals(
        "webtunnel [ip] [relay] sni-imitation=[hidden] url=[hidden] ver=0.0.3",
        redact("webtunnel [2001:db8::7]:443 $fingerprint sni-imitation=a.example,b.example url=https://secret.example/path ver=0.0.3"),
    )

    @Test fun `a snowflake line loses fronts and credentials`() = assertEquals(
        "snowflake [ip] [relay] fingerprint=[hidden] sqsqueue=[hidden] sqscreds=[hidden] ice=[hidden] utls-imitate=hello",
        redact("snowflake 192.0.2.5:80 $fingerprint fingerprint=$fingerprint sqsqueue=https://sqs.example/1 sqscreds=abc ice=stun:a.example:3478 utls-imitate=hello"),
    )

    @Test fun `arguments joined as for SOCKS are hidden whole`() =
        assertEquals("args cert=[hidden]", redact("args cert=abc;iat-mode=0"))

    @Test fun `Tor's own messages about a bridge`() {
        assertEquals(
            "[notice] new bridge descriptor [hidden] (fresh): [relay] at [ip]",
            redact("[notice] new bridge descriptor 'mybridge' (fresh): \$$fingerprint~mybridge [${"A".repeat(43)}] at 192.0.2.1"),
        )
        assertEquals(
            "[warn] Problem bootstrapping. Stuck at 5% (conn): Connecting to a relay. (Connection refused; CONNECTREFUSED; count 10; recommendation warn; host [relay] at [ip])",
            redact("[warn] Problem bootstrapping. Stuck at 5% (conn): Connecting to a relay. (Connection refused; CONNECTREFUSED; count 10; recommendation warn; host $fingerprint at 192.0.2.1:443)"),
        )
        assertEquals("[warn] Error parsing Bridge address '[ip]'", redact("[warn] Error parsing Bridge address '192.0.2.300'"))
    }

    @Test fun `lyrebird's messages`() {
        assertEquals("Using TLS SNI: [host]", redact("Using TLS SNI: www.example.com"))
        assertEquals(
            "Error dialing: dial tcp: lookup [host]: no such host",
            redact("Error dialing: dial tcp: lookup front.example.net: no such host"),
        )
        assertEquals("broker failure Post \"https://[host]\": EOF", redact("broker failure Post \"https://broker.example/client?x=1\": EOF"))
    }

    @Test fun `host names people visit`() {
        assertEquals("connecting to [host]:443", redact("connecting to www.bbc.co.uk:443"))
        assertEquals("connecting to [host]", redact("connecting to xn--e1afmkfd.xn--p1ai"))
        assertEquals("connecting to [host] now.", redact("connecting to пример.рф now."))
        assertEquals("failed to connect to [host]/[ip] (port 443)", redact("failed to connect to example.com/192.0.2.44 (port 443)"))
        assertEquals("Visit [host].", redact("Visit example.com."))
    }

    @Test fun `onion addresses with and without their ending`() {
        assertEquals("open [onion]:80", redact("open www.$onion.onion:80"))
        assertEquals("REND_QUERY=[onion] X", redact("REND_QUERY=$onion X"))
        assertEquals("http://[host]", redact("http://$onion.onion/page"))
    }

    @Test fun `every form of IPv6`() {
        val forms = listOf(
            "2001:db8::1", "[2001:db8::1]", "[2001:db8::1]:443", "2001:db8:1:2:3:4:5:6", "fe80::1%wlan0",
            "::ffff:192.0.2.1", "2001:db8::",
        )
        forms.forEach { assertEquals("from [ip] to", redact("from $it to")) }
    }

    @Test fun `what helps to find a fault stays`() {
        stays("Dec 22 23:01:25.302 [notice] Tor 0.4.9.18 (git-5c3821948ec0b73c) running on Linux with Libevent 2.1.13-stable, OpenSSL 3.5.10, Zlib 1.4")
        stays("[notice] Opening Socks listener on 127.0.0.1:54458")
        stays("[warn] Could not bind to 127.0.0.1:54458: Address already in use. Is Tor already running?")
        stays("[notice] Bootstrapped 25% (requesting_status): Asking for networkstatus consensus")
        stays("Learn how to be safe at https://support.torproject.org/faq/staying-anonymous/")
        stays("java.net.SocketTimeoutException: timeout")
        stays("/data/user/0/io.github.center2055.onionhop.debug/files/tor-ipc/control and libTor.so")
        stays("listening on [::1]:80 and ::")
    }

    @Test fun `redacting twice changes nothing`() {
        val once = redact("obfs4 192.0.2.1:443 $fingerprint cert=abc https://a.example/x b.example $onion.onion")
        assertEquals(once, redact(once))
        assertFalse(once.contains("example"))
    }
}
