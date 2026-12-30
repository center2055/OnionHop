package io.github.center2055.onionhop.engine

import io.github.center2055.onionhop.core.Attempt
import io.github.center2055.onionhop.core.Bootstrap
import io.github.center2055.onionhop.core.tor.TorEvent
import io.github.center2055.onionhop.core.tor.TorrcWriter
import java.io.IOException
import kotlin.time.Duration
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.StateFlow

/** Runs Tor, one process at a time. */
interface TorEngine {
    /** Tor's version line. Fails with [TorStartException.WrongBinary] if Tor cannot run on this device. */
    suspend fun checkBinary(): String

    /**
     * Starts a fresh Tor for one attempt and returns as soon as it answers, before it is connected. A Tor from an
     * earlier attempt is stopped first. [exitCountry] is two letters, or null for any.
     *
     * Fails with [TorStartException], with [IOException] if the phone cannot store Tor's files, and with
     * [IllegalArgumentException] if a bridge or another value must not go into Tor's configuration.
     */
    suspend fun start(
        attempt: Attempt,
        socksPort: Int,
        exitCountry: String? = null,
        networkEnabled: Boolean = true,
        proxyEnabled: Boolean = false,
        proxyAllowLan: Boolean = false,
        proxySocksPort: Int = TorrcWriter.PROXY_SOCKS_PORT,
        proxyHttpPort: Int = TorrcWriter.PROXY_HTTP_PORT,
    ): TorSession

    /** Whether the list of relays that Tor loaded last has an exit in [country], two letters. True if that is unknown. */
    suspend fun hasExitIn(country: String): Boolean
}

/** One running Tor. Once it has ended, every call that talks to it fails with [IOException]. */
interface TorSession {
    /** Never goes back within one session. */
    val bootstrap: StateFlow<Bootstrap>

    /** Without replay: collect it right after the start. */
    val events: SharedFlow<TorEvent>

    /** Returns the exit code when Tor ends, for whatever reason. 137 means that Android killed it. */
    suspend fun awaitExit(): Int

    /** Two letters, or null for any country. */
    suspend fun setExitCountry(country: String?)

    /** Uses new routes for new connections and returns how long Tor waits before it does that. */
    suspend fun newIdentity(): Duration

    /** The route that new connections most likely take, from the entry to the exit. Empty while there is none. */
    suspend fun route(): List<RouteHop>

    /** The ids of the circuits with an open connection to [server] (host:port). */
    suspend fun circuitsTo(server: String): Set<String>

    /** The route to the [exit] address that a request found out, which took one of these [circuits]. Empty if unknown. */
    suspend fun routeFrom(exit: String, circuits: Set<String>): List<RouteHop>

    /** Tor's own answer for an address: two lower-case letters, or null if it does not know. */
    suspend fun countryOf(ip: String): String?

    /** Off and on again makes Tor drop connections that died with the previous network. */
    suspend fun setNetworkEnabled(enabled: Boolean)

    /** Returns when the process has ended. */
    suspend fun stop()
}

/** [countryCode] is in lower case, and null for a bridge or if it is unknown. */
data class RouteHop(val nickname: String?, val countryCode: String?)

/** Tor did not get as far as answering. [log] is the end of its output, already redacted. */
sealed class TorStartException(message: String, val log: List<String> = emptyList(), cause: Throwable? = null) :
    Exception(message, cause) {

    /** The app file is for another kind of processor, or damaged. */
    class WrongBinary(detail: String, log: List<String> = emptyList(), cause: Throwable? = null) :
        TorStartException("Tor cannot run on this device: $detail", log, cause)

    class ConfigRefused(log: List<String>) : TorStartException("Tor refused its configuration", log)
    class PortInUse(val port: Int, log: List<String>) : TorStartException("Port $port is taken", log)
    class Ended(val exitCode: Int, log: List<String>) : TorStartException("Tor ended with $exitCode", log)
    class NoAnswer(log: List<String>, cause: Throwable?) : TorStartException("Tor does not answer", log, cause)
}
