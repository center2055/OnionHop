package io.github.center2055.onionhop.vpn

import io.github.center2055.onionhop.AttemptFailure
import io.github.center2055.onionhop.FailReason
import io.github.center2055.onionhop.core.Bootstrap
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.engine.RouteHop
import io.github.center2055.onionhop.net.SocksPort
import kotlin.time.Duration

/** Finds a way into Tor: plans the attempts, runs them and checks that websites load. */
interface Connector {
    /**
     * Returns when Tor carries traffic, every way has failed or there is no internet. [onProgress] may be called
     * from any thread.
     *
     * Cancelling the call ends every process it started and is never recorded as a failed attempt. A call waits
     * until the Tor of an earlier call is gone, because they share one data directory.
     */
    suspend fun connect(request: ConnectRequest, onProgress: (ConnectProgress) -> Unit): ConnectOutcome
}

data class ConnectRequest(
    /** Tor listens here. Release it right before a Tor starts, and guard it again when that Tor has ended. */
    val socksPort: SocksPort,
    /** The way that worked until a moment ago: try it once before the full plan. */
    val tryFirst: Transport?,
    /** Two lowercase letters, or null for any country. */
    val exitCountry: String?,
    /** Whether Tor opens the public SOCKS5/HTTP listeners for this connection. */
    val proxyEnabled: Boolean = false,
    /** Whether those listeners accept the local network instead of only this phone. */
    val proxyAllowLan: Boolean = false,
    /** Local SOCKS5 port of those listeners. */
    val proxySocksPort: Int = io.github.center2055.onionhop.core.tor.TorrcWriter.PROXY_SOCKS_PORT,
    /** Local HTTP CONNECT port of those listeners. */
    val proxyHttpPort: Int = io.github.center2055.onionhop.core.tor.TorrcWriter.PROXY_HTTP_PORT,
)

sealed interface ConnectProgress {
    data class Attempting(
        val transport: Transport,
        val attempt: Int,
        val attempts: Int,
        val bootstrap: Bootstrap,
        val lastFailure: AttemptFailure?,
    ) : ConnectProgress

    /** Tor is ready; whether websites load through it is being tried. */
    data class Checking(val transport: Transport) : ConnectProgress
}

sealed interface ConnectOutcome {
    data class Ready(val session: TorSession) : ConnectOutcome
    data class Failed(
        val reason: FailReason,
        val furthestPercent: Int = 0,
        val transport: Transport? = null,
        val attempts: Int = 0,
        val proxyPort: Int? = null,
    ) : ConnectOutcome

    /** The phone has a network, but no way to the internet, so nothing is known about the ways into Tor. */
    data object NoInternet : ConnectOutcome
}

/** A running Tor that has passed the traffic check. When Tor breaks, [awaitEnd] says so; the other calls do not throw. */
interface TorSession {
    val transport: Transport
    val socksPort: Int

    /** Returns once Tor has ended or no longer carries traffic. */
    suspend fun awaitEnd()

    /** Tor's own answer for an exit address: two lowercase letters, or null if it does not know. */
    suspend fun countryOf(ip: String): String?

    /** The route that new connections most likely take, from the entry to the exit. Empty while there is none. */
    suspend fun route(): List<RouteHop>

    /** The ids of the circuits with an open connection to [server] (host:port). */
    suspend fun circuitsTo(server: String): Set<String>

    /** The route to the [exit] address that a request found out, which took one of these [circuits]. Empty if unknown. */
    suspend fun routeFrom(exit: String, circuits: Set<String>): List<RouteHop>

    /** New connections use a new route once the returned time is over. */
    suspend fun newIdentity(): Duration

    /** Changes the exit country of the running Tor; null means any country. */
    suspend fun setExitCountry(countryCode: String?)

    /** Ends Tor and its helpers, by force after a few seconds. */
    suspend fun stop()
}
