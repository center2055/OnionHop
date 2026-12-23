package io.github.center2055.onionhop.engine

import io.github.center2055.onionhop.core.Bootstrap
import io.github.center2055.onionhop.core.tor.Circuit
import io.github.center2055.onionhop.core.tor.ControlText
import io.github.center2055.onionhop.core.tor.NewIdentityLimit
import io.github.center2055.onionhop.core.tor.Relay
import io.github.center2055.onionhop.core.tor.TorEvent
import io.github.center2055.onionhop.core.tor.TorEvents
import io.github.center2055.onionhop.core.tor.TorrcWriter
import io.github.center2055.onionhop.core.tor.circuitsTo
import io.github.center2055.onionhop.core.tor.forTraffic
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
        val circuit = circuits().forTraffic().firstOrNull() ?: return emptyList()
        return hops(circuit)
    }

    suspend fun circuitsTo(server: String): Set<String> = circuitsTo(server, client.getInfo("stream-status"))

    /**
     * The route of a request that came from the address [exit] and took one of the circuits [ids]. Tor keeps several, so
     * it need not be the newest one. If none of them is there any more, another one with the same exit has to do.
     */
    suspend fun routeFrom(exit: String, ids: Set<String>): List<RouteHop> {
        val circuits = circuits()
        val used = circuits.filter { it.isComplete && it.id in ids }
        val candidates = used.ifEmpty { circuits.forTraffic() }
        val exitCountry = countryOf(exit)
        // Several exits only if an app is connected to the same server.
        val circuit = used.takeIf { all -> all.distinctBy { it.path.last().fingerprint }.size == 1 }?.first()
            ?: candidates.firstOrNull { address(it.path.last()) == exit }
            ?: candidates.firstOrNull { exitCountry != null && country(it.path.last()) == exitCountry }
            ?: return emptyList()
        // An exit can send from another address than the one in the list, and that one can be in another country.
        val hops = hops(circuit)
        return hops.dropLast(1) + hops.last().let { it.copy(countryCode = exitCountry ?: it.countryCode) }
    }

    suspend fun countryOf(ip: String): String? =
        client.getInfo("ip-to-country/$ip").lowercase().takeIf { it != UNKNOWN_COUNTRY }

    suspend fun shutdown() {
        client.send("SIGNAL SHUTDOWN")
    }

    override fun close() = client.close()

    private suspend fun circuits(): List<Circuit> = Circuit.parseAll(client.getInfo("circuit-status"))

    private suspend fun hops(circuit: Circuit) = circuit.path.map { RouteHop(it.nickname, country(it)) }

    private suspend fun country(relay: Relay): String? = address(relay)?.let { countryOf(it) }

    private suspend fun address(relay: Relay): String? = try {
        relayAddress(client.getInfo("ns/id/${relay.fingerprint}"))
    } catch (_: ControlCommandException) {
        null // a bridge is in no public list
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
