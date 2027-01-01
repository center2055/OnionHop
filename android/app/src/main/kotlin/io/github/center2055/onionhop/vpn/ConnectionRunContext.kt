package io.github.center2055.onionhop.vpn

import io.github.center2055.onionhop.ConnectionState
import io.github.center2055.onionhop.core.Transport
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.ensureActive

/**
 * The part of a connection run that a [ConnectionStrategy] may use.
 *
 * It contains only the shared machinery: the current service and options, the tunnel, Tor sessions and the state.
 * Mode decisions stay in strategies, so the run does not need to know which surfaces are active.
 */
internal interface ConnectionRunContext {
    val parts: ConnectionParts
    val tunnel: TunSession

    /** The service that currently keeps this connection alive, or null while Android has not started it yet. */
    val host: ConnectionHost?
    val trigger: ConnectTrigger

    /** Set by strategies and by tunnel settings: while true the TUN must be open before Tor is allowed to carry traffic. */
    var holdsTraffic: Boolean
    val currentState: ConnectionState

    fun log(line: String)
    fun updateState(transform: (ConnectionState) -> ConnectionState)

    /** Shows the short DNS check of a tunnel mode, preserving the Reconnecting state after a lost connection. */
    fun showChecking(transport: Transport)

    /** Closes a TUN left over by an earlier run. Only modes without a tunnel call this. */
    suspend fun closeTunnel()

    /** Ends the current Tor session, offers the public proxy ports to it and lets the mode turn its names off. */
    suspend fun stopSession()
}

/**
 * Runs [block], but turns an unexpected exception into [fallback] after logging its type.
 *
 * Cancellation is not an error and is always rethrown. A strategy must not let a failure in one surface turn into a
 * crash of the process: that would also close the tunnel and let traffic out.
 */
internal suspend fun <T> surviving(fallback: T, log: (String) -> Unit, block: suspend () -> T): T = try {
    block()
} catch (e: Exception) {
    currentCoroutineContext().ensureActive()
    log("Unexpected error: ${e.javaClass.name}")
    fallback
}
