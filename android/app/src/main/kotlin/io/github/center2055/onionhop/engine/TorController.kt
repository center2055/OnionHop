package io.github.center2055.onionhop.engine

import io.github.center2055.onionhop.core.Bootstrap
import io.github.center2055.onionhop.core.tor.Circuit
import io.github.center2055.onionhop.core.tor.ControlText
import io.github.center2055.onionhop.core.tor.NewIdentityLimit
import io.github.center2055.onionhop.core.tor.Relay
import io.github.center2055.onionhop.core.tor.TorEvent
import io.github.center2055.onionhop.core.tor.TorEvents
import io.github.center2055.onionhop.core.tor.TorrcWriter
import io.github.center2055.onionhop.core.tor.current
import io.github.center2055.onionhop.core.tor.relayAddress
import java.io.Closeable
import kotlin.time.Duration
import kotlin.time.Duration.Companion.milliseconds
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.channels.BufferOverflow
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update

/** What the app asks a running Tor to do, in the words of its control port. */
class TorController(
    connection: ControlConnection,
    private val newIdentityLimit: NewIdentityLimit,
    io: CoroutineDispatcher = Dispatchers.IO,
) : Closeable {
    private val mutableBootstrap = MutableStateFlow(Bootstrap(percent = 0, tag = "starting"))
    private val mutableEvents = MutableSharedFlow<TorEvent>(
        extraBufferCapacity = EVENT_BUFFER,
        onBufferOverflow = BufferOverflow.DROP_OLDEST,
    )

    // Last, because events can arrive as soon as it exists.
    private val client = ControlClient(connection, io) { TorEvents.parse(it).forEach(::publish) }

    val bootstrap: StateFlow<Bootstrap> = mutableBootstrap.asStateFlow()
    val events: SharedFlow<TorEvent> = mutableEvents.asSharedFlow()

    /** Must come first. Tor ends when this connection does, so it can never outlive the app. */
    suspend fun open(cookie: ByteArray) {
        client.send("AUTHENTICATE " + cookie.joinToString("") { "%02x".format(it) })
        client.send("TAKEOWNERSHIP")
        client.send("SETEVENTS ${TorEvents.SUBSCRIPTION}")
        TorEvents.clientStatus(client.getInfo("status/bootstrap-phase")).forEach(::publish)
    }

    suspend fun processId(): Int? = client.getInfo("process/pid").toIntOrNull()

    /** Tor drops the circuits it has when this changes, so new connections use the new country at once. */
    suspend fun setExitCountry(country: String?) {
        client.send(
            if (country == null) "RESETCONF ExitNodes"
            else "SETCONF ExitNodes=${ControlText.quote(TorrcWriter.exitNodes(country))}",
        )
    }

    suspend fun newIdentity(): Duration {
        client.send("SIGNAL NEWNYM")
        return newIdentityLimit.request().milliseconds
    }

    suspend fun setNetworkEnabled(enabled: Boolean) {
        client.send("SETCONF DisableNetwork=${if (enabled) 0 else 1}")
    }

    suspend fun route(): List<RouteHop> {
        val circuit = Circuit.parseAll(client.getInfo("circuit-status")).current() ?: return emptyList()
        return circuit.path.map { RouteHop(it.nickname, country(it)) }
    }

    suspend fun countryOf(ip: String): String? =
        client.getInfo("ip-to-country/$ip").lowercase().takeIf { it != UNKNOWN_COUNTRY }

    suspend fun shutdown() {
        client.send("SIGNAL SHUTDOWN")
    }

    override fun close() = client.close()

    private suspend fun country(relay: Relay): String? {
        val status = try {
            client.getInfo("ns/id/${relay.fingerprint}")
        } catch (_: ControlCommandException) {
            return null // a bridge is in no public list
        }
        return relayAddress(status)?.let { countryOf(it) }
    }

    private fun publish(event: TorEvent) {
        if (event is TorEvent.Bootstrapping) {
            // The answer to the first question can be older than an event that overtook it on another thread.
            mutableBootstrap.update { if (event.bootstrap.percent < it.percent) it else event.bootstrap }
        }
        mutableEvents.tryEmit(event)
    }

    private companion object {
        const val EVENT_BUFFER = 256
        const val UNKNOWN_COUNTRY = "??"
    }
}
