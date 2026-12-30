package io.github.center2055.onionhop.core.tor

import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.core.Transport
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test

class TorrcWriterTest {
    private val config = TorrcConfig(
        dataDirectory = "/data/user/0/app/no_backup/tor/data",
        geoIpFile = "/data/user/0/app/no_backup/tor/geoip",
        controlSocket = "/data/user/0/app/files/tor-ipc/control",
        cookieFile = "/data/user/0/app/files/tor-ipc/cookie",
        lyrebird = "/data/app/~~a_B-1==/app-x==/lib/arm64/libLyrebird.so",
        ownerPid = 4711,
        socksPort = 40123,
    )
    private val obfs4 = bridge("obfs4 192.0.2.1:443 0123456789ABCDEF0123456789ABCDEF01234567 cert=abc iat-mode=0")

    private fun bridge(raw: String, transport: Transport = Transport.OBFS4) =
        BridgeLine(raw, transport, "192.0.2.1", 443, null, emptyMap())

    private fun refused(config: TorrcConfig) {
        assertThrows(IllegalArgumentException::class.java) { TorrcWriter.write(config) }
    }

    @Test fun `direct Tor`() = assertEquals(
        """
        DataDirectory /data/user/0/app/no_backup/tor/data
        GeoIPFile /data/user/0/app/no_backup/tor/geoip
        Log notice stdout
        SocksPort 127.0.0.1:40123 PreferSOCKSNoAuth
        ControlPort unix:/data/user/0/app/files/tor-ipc/control
        CookieAuthentication 1
        CookieAuthFile /data/user/0/app/files/tor-ipc/cookie
        __OwningControllerProcess 4711
        ClientOnly 1
        AvoidDiskWrites 1
        DormantCanceledByStartup 1
        ConnectionPadding auto

        """.trimIndent(),
        TorrcWriter.write(config),
    )

    @Test fun `bridges and exit country`() {
        val added = TorrcWriter.write(config.copy(bridges = listOf(obfs4), exitCountry = "SE")).lines().drop(12)
        assertEquals(
            listOf(
                "UseBridges 1",
                "ClientTransportPlugin obfs4,webtunnel,snowflake,meek_lite exec /data/app/~~a_B-1==/app-x==/lib/arm64/libLyrebird.so",
                "Bridge ${obfs4.raw}",
                "ExitNodes {se}",
                "",
            ),
            added,
        )
    }

    private val vanilla = bridge("192.0.2.7:9001 0123456789ABCDEF0123456789ABCDEF01234567", Transport.VANILLA)

    @Test fun `vanilla bridges have no name and need no program`() {
        val ipv6 = bridge("[2001:db8::1]:443 0123456789ABCDEF0123456789ABCDEF01234567", Transport.VANILLA)
        val added = TorrcWriter.write(config.copy(bridges = listOf(vanilla, ipv6))).lines().drop(12)
        assertEquals(listOf("UseBridges 1", "Bridge ${vanilla.raw}", "Bridge ${ipv6.raw}", ""), added)
    }

    @Test fun `one bridge with a transport is enough to need the program`() {
        val added = TorrcWriter.write(config.copy(bridges = listOf(vanilla, obfs4))).lines().drop(12)
        assertTrue(added[1].startsWith("ClientTransportPlugin obfs4,webtunnel,snowflake,meek_lite exec "))
        assertEquals(listOf("Bridge ${vanilla.raw}", "Bridge ${obfs4.raw}", ""), added.drop(2))
    }

    @Test fun `starts without network on request`() {
        assertTrue("DisableNetwork 1\n" in TorrcWriter.write(config.copy(networkEnabled = false)))
        assertFalse("DisableNetwork" in TorrcWriter.write(config))
    }

    @Test fun `VPN mode opens no public proxy listener`() {
        val torrc = TorrcWriter.write(config)
        assertFalse("SocksPort 127.0.0.1:9050" in torrc)
        assertFalse("HTTPTunnelPort" in torrc)
    }

    @Test fun `proxy and VPN plus proxy open the public listeners on loopback`() {
        val torrc = TorrcWriter.write(config.copy(proxyEnabled = true))
        assertTrue("SocksPort 127.0.0.1:9050 IsolateSOCKSAuth\n" in torrc)
        assertTrue("HTTPTunnelPort 127.0.0.1:9080 IsolateSOCKSAuth\n" in torrc)
        assertTrue("SocksPort 127.0.0.1:40123 PreferSOCKSNoAuth\n" in torrc)
    }

    @Test fun `LAN moves only the public listeners off loopback`() {
        val torrc = TorrcWriter.write(config.copy(proxyEnabled = true, proxyAllowLan = true))
        assertTrue("SocksPort 0.0.0.0:9050 IsolateSOCKSAuth\n" in torrc)
        assertTrue("HTTPTunnelPort 0.0.0.0:9080 IsolateSOCKSAuth\n" in torrc)
        assertTrue("SocksPort 127.0.0.1:40123 PreferSOCKSNoAuth\n" in torrc)
        assertFalse("SocksPort 127.0.0.1:9050" in torrc)
    }

    @Test fun `the public proxy listeners use the chosen ports`() {
        val torrc = TorrcWriter.write(config.copy(proxyEnabled = true, proxySocksPort = 10000, proxyHttpPort = 10080))
        assertTrue("SocksPort 127.0.0.1:10000 IsolateSOCKSAuth\n" in torrc)
        assertTrue("HTTPTunnelPort 127.0.0.1:10080 IsolateSOCKSAuth\n" in torrc)
        assertFalse("SocksPort 127.0.0.1:9050" in torrc)
        assertFalse("HTTPTunnelPort 127.0.0.1:9080" in torrc)
        assertTrue("SocksPort 127.0.0.1:40123 PreferSOCKSNoAuth\n" in torrc)
    }

    @Test fun `proxy ports must be usable and different`() {
        listOf(0, 80, -1, 1023, 65536).forEach {
            refused(config.copy(proxyEnabled = true, proxySocksPort = it))
            refused(config.copy(proxyEnabled = true, proxyHttpPort = it))
        }
        refused(config.copy(proxyEnabled = true, proxySocksPort = 10000, proxyHttpPort = 10000))
    }

    @Test fun `a bridge line cannot add an option`() {
        listOf("\n", "\r", "\r\n", "\u0000", "\u0085", "\u2028").forEach {
            refused(config.copy(bridges = listOf(bridge("obfs4 192.0.2.1:443${it}SocksPort 0.0.0.0:9050"))))
        }
    }

    @Test fun `a bridge line cannot be cut short by a comment or change its kind`() {
        refused(config.copy(bridges = listOf(bridge("obfs4 192.0.2.1:443 url=https://a.example/#x"))))
        refused(config.copy(bridges = listOf(bridge("192.0.2.1:443"))))
        refused(config.copy(bridges = listOf(bridge("192.0.2.1:443", Transport.DIRECT))))
        refused(config.copy(bridges = listOf(bridge("", Transport.OBFS4))))
        listOf(obfs4.raw, "vanilla ${vanilla.raw}", "192.0.2.1:443", "${vanilla.raw} cert=abc", "").forEach {
            refused(config.copy(bridges = listOf(bridge(it, Transport.VANILLA))))
        }
    }

    @Test fun `at most six bridges`() {
        TorrcWriter.write(config.copy(bridges = List(6) { obfs4 }))
        refused(config.copy(bridges = List(7) { obfs4 }))
    }

    @Test fun `bad values are refused`() {
        listOf("", "s", "swe", "s}", "{s", "s\n", "é1").forEach { refused(config.copy(exitCountry = it)) }
        listOf(0, -1, 65536).forEach { refused(config.copy(socksPort = it)) }
        refused(config.copy(ownerPid = 0))
        listOf("", "relative/path", "/with space", "/line\nbreak", "/a#b", "/a\"b").forEach {
            refused(config.copy(dataDirectory = it))
            refused(config.copy(geoIpFile = it))
            refused(config.copy(controlSocket = it))
            refused(config.copy(cookieFile = it))
            refused(config.copy(lyrebird = it, bridges = listOf(obfs4)))
        }
    }

    @Test fun `the control socket path must fit into a socket address`() {
        TorrcWriter.write(config.copy(controlSocket = "/" + "a".repeat(105)))
        refused(config.copy(controlSocket = "/" + "a".repeat(106)))
    }
}
