package io.github.center2055.onionhop.core.tor

import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.core.Transport

/** Everything that differs between two Tor processes. Paths are absolute. */
data class TorrcConfig(
    val dataDirectory: String,
    val geoIpFile: String,
    /** In a directory of mode 0700, or Tor refuses it. */
    val controlSocket: String,
    val cookieFile: String,
    val lyrebird: String,
    val ownerPid: Int,
    val socksPort: Int,
    /** Whether the public SOCKS5 and HTTP CONNECT listeners are opened for proxy clients. */
    val proxyEnabled: Boolean = false,
    /** Whether those listeners accept the local network too, instead of only this phone. */
    val proxyAllowLan: Boolean = false,
    /** Local SOCKS5 port of the public proxy listeners. Not the tunnel's own random port. */
    val proxySocksPort: Int = TorrcWriter.PROXY_SOCKS_PORT,
    /** Local HTTP CONNECT port of the public proxy listeners. */
    val proxyHttpPort: Int = TorrcWriter.PROXY_HTTP_PORT,
    val bridges: List<BridgeLine> = emptyList(),
    /** Two letters, or null for any country. */
    val exitCountry: String? = null,
    /** False starts Tor without any connection until it is switched on over the control port. */
    val networkEnabled: Boolean = true,
)

/**
 * Writes the torrc. Every value is checked first and a bad one throws [IllegalArgumentException]: a line break in a
 * pasted bridge must never become an option of its own.
 */
object TorrcWriter {
    /** Tor asks all bridges it knows at once, so every line more shows one more bridge to a watching network. */
    const val MAX_BRIDGES = 6

    /** sun_path holds 108 bytes with the closing zero, and Tor does not start with a longer name. */
    private const val MAX_SOCKET_PATH_BYTES = 106

    private val PORTS = 1..65535
    private val PATH = Regex("""/[A-Za-z0-9/._~=+@,-]+""")

    // Printable ASCII without '#', which Tor reads as the start of a comment.
    private val BRIDGE_LINE = Regex("""[\x20-\x22\x24-\x7E]+""")

    /** Tor would take any other first word for the name of a transport. */
    private val VANILLA_LINE = Regex("""[0-9A-Fa-f.:\[\]]+:\d{1,5} [0-9A-Fa-f]{40}""")

    /** Default local ports of Proxy Mode, used when the user has not chosen other ones. */
    const val PROXY_SOCKS_PORT = 9050
    const val PROXY_HTTP_PORT = 9080

    /** Public proxy listeners use unprivileged ports, like every other port the app opens. */
    const val PROXY_PORT_MIN = 1024
    const val PROXY_PORT_MAX = 65535

    /**
     * The address the public proxy listeners bind. The VPN's internal port always stays on loopback; only the two
     * public listeners follow this, and only when the user explicitly allows the local network.
     */
    fun proxyHost(allowLan: Boolean): String = if (allowLan) "0.0.0.0" else "127.0.0.1"

    fun write(config: TorrcConfig): String = buildString {
        option("DataDirectory", path(config.dataDirectory))
        option("GeoIPFile", path(config.geoIpFile))
        option("Log", "notice stdout")
        option("SocksPort", "127.0.0.1:${port(config.socksPort)} PreferSOCKSNoAuth")
        /*
         * The listening ports for apps and devices that speak SOCKS5 or HTTP CONNECT. They are separate from the
         * internal port above for two reasons: the tunnel must keep its random, guarded loopback port, and the proxy
         * listeners must NOT use PreferSOCKSNoAuth. With that flag Tor would choose "no authentication" even when a
         * client offers a username, and IsolateSOCKSAuth could then not give that client its own circuit. Tor accepts
         * an empty password on purpose (RFC 1929 says otherwise), so every client can pick a username and leave the
         * password empty. The ports are fixed by Proxy Mode's public contract; if one is taken Tor fails to start.
         * PreferSOCKSNoAuth and IsolateSOCKSAuth on the internal port stay untouched. Whether these two lines exist
         * at all is decided by the connection mode, and only an explicit LAN setting moves them off loopback.
         */
        if (config.proxyEnabled) {
            val host = proxyHost(config.proxyAllowLan)
            require(config.proxySocksPort != config.proxyHttpPort) { "The two proxy ports are the same" }
            option("SocksPort", "$host:${proxyPort(config.proxySocksPort)} IsolateSOCKSAuth")
            option("HTTPTunnelPort", "$host:${proxyPort(config.proxyHttpPort)} IsolateSOCKSAuth")
        }
        option("ControlPort", "unix:${socketPath(config.controlSocket)}")
        option("CookieAuthentication", "1")
        option("CookieAuthFile", path(config.cookieFile))
        option("__OwningControllerProcess", pid(config.ownerPid))
        option("ClientOnly", "1")
        option("AvoidDiskWrites", "1")
        option("DormantCanceledByStartup", "1")
        option("ConnectionPadding", "auto")
        if (!config.networkEnabled) option("DisableNetwork", "1")
        if (config.bridges.isNotEmpty()) {
            require(config.bridges.size <= MAX_BRIDGES) { "More than $MAX_BRIDGES bridges" }
            option("UseBridges", "1")
            if (config.bridges.any { it.transport.isPluggable }) {
                val transports = Transport.entries.filter { it.isPluggable }.joinToString(",") { it.id }
                option("ClientTransportPlugin", "$transports exec ${path(config.lyrebird)}")
            }
            config.bridges.forEach { option("Bridge", bridge(it)) }
        }
        config.exitCountry?.let { option("ExitNodes", exitNodes(it)) }
    }

    /** The value of ExitNodes for a country, also for changing it on a running Tor. */
    fun exitNodes(country: String): String {
        require(country.length == 2 && country.all { it in 'a'..'z' || it in 'A'..'Z' }) { "Not a country code" }
        return "{${country.lowercase()}}"
    }

    private fun StringBuilder.option(name: String, value: String) {
        append(name).append(' ').append(value).append('\n')
    }

    private fun path(value: String): String {
        require(PATH.matches(value)) { "Not a usable path" }
        return value
    }

    private fun socketPath(value: String): String {
        require(value.toByteArray().size <= MAX_SOCKET_PATH_BYTES) { "The control socket path is too long" }
        return path(value)
    }

    private fun port(value: Int): Int {
        require(value in PORTS) { "Not a port" }
        return value
    }

    private fun proxyPort(value: Int): Int {
        require(value in PROXY_PORT_MIN..PROXY_PORT_MAX) { "Not a proxy port" }
        return value
    }

    private fun pid(value: Int): String {
        require(value > 0) { "Not a process id" }
        return value.toString()
    }

    private fun bridge(line: BridgeLine): String {
        require(line.transport != Transport.DIRECT) { "A bridge needs a transport" }
        require(BRIDGE_LINE.matches(line.raw)) { "A character that is not allowed in a bridge line" }
        val fitsTransport =
            if (line.transport == Transport.VANILLA) VANILLA_LINE.matches(line.raw)
            else line.raw.startsWith("${line.transport.id} ")
        require(fitsTransport) { "The bridge line does not start with its transport" }
        return line.raw
    }
}
