package io.github.center2055.onionhop.vpn

import io.github.center2055.onionhop.AttemptFailure
import io.github.center2055.onionhop.FailReason
import io.github.center2055.onionhop.core.Bootstrap
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.engine.RouteHop

/** Finds a way into Tor: plans the attempts, runs them and checks that websites load. */
interface Connector {
    /**
     * Returns when Tor carries traffic or every way has failed. [onProgress] may be called from any thread.
     *
     * Cancelling the call ends every process it started and is never recorded as a failed attempt. A call waits
     * until the Tor of an earlier call is gone, because they share one data directory.
     */
    suspend fun connect(request: ConnectRequest, onProgress: (ConnectProgress) -> Unit): ConnectOutcome
}

data class ConnectRequest(
    /**
     * Tor should listen here: an open tunnel already points at it. If another app has taken the port, use a new one
     * and say so in [TorSession.socksPort].
     */
    val socksPort: Int,
    /** The way that worked until a moment ago: try it once before the full plan. */
    val tryFirst: Transport?,
    /** Two lowercase letters, or null for any country. */
    val exitCountry: String?,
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

    /** The phone has a network, but no way to the internet. The connector goes on trying by itself. */
    data object NoInternet : ConnectProgress
}

sealed interface ConnectOutcome {
    data class Ready(val session: TorSession) : ConnectOutcome
    data class Failed(
        val reason: FailReason,
        val furthestPercent: Int = 0,
        val transport: Transport? = null,
        val attempts: Int = 0,
    ) : ConnectOutcome
}

/** A running Tor that has passed the traffic check. When Tor breaks, [awaitEnd] says so; the other calls do not throw. */
interface TorSession {
    val transport: Transport
    val socksPort: Int

    /** Returns once Tor has ended or no longer carries traffic. */
    suspend fun awaitEnd()

    /** Tor's own answer for an exit address: two lowercase letters, or null if it does not know. */
    suspend fun countryOf(ip: String): String?

    /** The route that new connections take, from the entry to the exit. Empty while there is none. */
    suspend fun route(): List<RouteHop>

    /** New connections use a new route from now on. */
    suspend fun newIdentity()

    /** Changes the exit country of the running Tor; null means any country. */
    suspend fun setExitCountry(countryCode: String?)

    /** Ends Tor and its helpers, by force after a few seconds. */
    suspend fun stop()
}
