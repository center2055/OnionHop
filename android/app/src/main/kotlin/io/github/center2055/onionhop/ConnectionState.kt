package io.github.center2055.onionhop

import io.github.center2055.onionhop.core.Bootstrap
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.core.tor.TorrcWriter
import io.github.center2055.onionhop.settings.ConnectionMode

/** The one truth about the connection. The VPN service owns it; Home, the notification and the tile only read it. */
sealed interface ConnectionState {
    data object Off : ConnectionState
    data object NeedsPermission : ConnectionState

    /** Network and country are being checked, before the first attempt. */
    data class Preparing(val holdsTraffic: Boolean) : ConnectionState

    data class Connecting(
        val transport: Transport,
        val attempt: Int,
        val attempts: Int,
        val bootstrap: Bootstrap,
        val lastFailure: AttemptFailure?,
        val holdsTraffic: Boolean,
    ) : ConnectionState

    /** Tor is ready; whether websites really load through it is being tried. */
    data class Checking(val transport: Transport, val holdsTraffic: Boolean) : ConnectionState

    data class Connected(
        val sinceElapsedRealtime: Long,
        val transport: Transport,
        val exit: ExitInfo?,
        val scope: AppScope,
        /** Tor works, but most apps do not: Android cannot reach the Private DNS server that the user has set. */
        val namesBlocked: Boolean = false,
        /** The mode this connection actually uses, which may differ from the settings after a change. */
        val mode: ConnectionMode = ConnectionMode.VPN,
        /** Whether this connection's public proxy listeners also accept the local network. */
        val proxyLan: Boolean = false,
        /** The SOCKS5 port those listeners use. */
        val proxySocksPort: Int = TorrcWriter.PROXY_SOCKS_PORT,
        /** The HTTP CONNECT port those listeners use. */
        val proxyHttpPort: Int = TorrcWriter.PROXY_HTTP_PORT,
    ) : ConnectionState

    /** Was connected and lost Tor. The tunnel stays up, so nothing leaves the phone. */
    data class Reconnecting(
        val transport: Transport,
        val bootstrap: Bootstrap?,
        /** The mode the interrupted connection used, for wording that must not promise a VPN it never had. */
        val mode: ConnectionMode = ConnectionMode.VPN,
    ) : ConnectionState
    data class NoInternet(val holdsTraffic: Boolean) : ConnectionState
    data class Failed(
        val reason: FailReason,
        val furthestPercent: Int,
        val transport: Transport?,
        val attempts: Int,
        val holdsTraffic: Boolean,
        /** The public proxy port that was already taken, when [reason] is PROXY_PORT_TAKEN. */
        val proxyPort: Int? = null,
    ) : ConnectionState
    data object Disconnecting : ConnectionState
}

data class AttemptFailure(val transport: Transport, val percent: Int)
data class ExitInfo(val ip: String, val countryCode: String?)

sealed interface AppScope {
    data object All : AppScope
    data class Only(val count: Int) : AppScope
    data class Except(val count: Int) : AppScope
}

enum class FailReason {
    NOTHING_GOT_THROUGH, TOR_STOPPED, WRONG_CLOCK, PERMISSION_DECLINED, OTHER_VPN_ALWAYS_ON, VPN_TURNED_OFF,
    WRONG_APP_FILE, NO_BRIDGES, NO_EXIT, INTERNAL, PROXY_PORT_TAKEN,
}
