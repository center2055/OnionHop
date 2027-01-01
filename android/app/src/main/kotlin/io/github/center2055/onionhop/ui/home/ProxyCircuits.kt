package io.github.center2055.onionhop.ui.home

import android.content.Context
import io.github.center2055.onionhop.core.tor.Circuit
import io.github.center2055.onionhop.core.tor.ControlText
import io.github.center2055.onionhop.engine.ControlClient
import io.github.center2055.onionhop.engine.LocalControlConnection
import io.github.center2055.onionhop.engine.TorFiles
import java.io.IOException
import java.util.concurrent.ConcurrentHashMap
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.flow
import kotlinx.coroutines.flow.flowOn

/**
 * One active circuit that may be used by a proxy client. [username] is the SOCKS5 login Tor reported in
 * `circuit-status`; null means the shared, unauthenticated circuit. [bytes] is user payload in both directions that
 * Tor has reported for this circuit since it was created. Passwords never enter this model.
 */
internal data class ProxyCircuit(
    val id: String,
    val username: String?,
    val bytes: Long,
)

/**
 * All circuits of one name. [username] is null for the shared group of circuits that no proxy client isolated with
 * a username. [bytes] is the sum of user payload of all circuits in the group.
 */
internal data class ProxyCircuitGroup(
    val username: String?,
    val bytes: Long,
)

/**
 * Groups the circuits by the name that Tor reported for them. All nameless circuits become one group, so a busy
 * Tor with many shared circuits does not fill the whole Home screen with the same label. Names keep the order in which
 * Tor first reported them; the group bytes are summed.
 */
internal fun groupProxyCircuits(circuits: List<ProxyCircuit>): List<ProxyCircuitGroup> {
    val totals = LinkedHashMap<String?, Long>()
    for (circuit in circuits) {
        totals[circuit.username] = (totals[circuit.username] ?: 0L) + circuit.bytes
    }
    return totals.map { (username, bytes) -> ProxyCircuitGroup(username, bytes) }
}

/**
 * Read-only monitor for the Proxy Mode test screen.
 *
 * It opens a second control connection while the caller collects it (only while Home is visible and Tor is connected),
 * authenticates with the app's cookie, subscribes to `CIRC_BW`, and polls `circuit-status` every few seconds for the
 * names and the active set. Tor emits `CIRC_BW` deltas; they are summed by circuit id. Tor accumulates the same
 * counters while no controller is subscribed, so active circuits do not lose bytes when Home is closed, and this
 * connection never sends `TAKEOWNERSHIP` (the existing TorController stays the owner).
 *
 * The payload uses `DELIVERED_READ + DELIVERED_WRITTEN`. Those fields split user data from Tor cell overhead; if an
 * older Tor does not send them, READ + WRITTEN is used. A failed or stopped Tor yields an empty list and a retry,
 * never an exception to the UI.
 */
internal fun proxyCircuitFlow(context: Context): Flow<List<ProxyCircuit>> = flow {
    val files = TorFiles(context)
    while (true) {
        val cookie = try {
            if (!files.isControlReady()) null else files.cookie.readBytes()
        } catch (_: IOException) {
            null
        }
        if (cookie == null) {
            emit(emptyList())
            delay(RETRY_MILLIS)
            continue
        }

        val totals = ConcurrentHashMap<String, Long>()
        var client: ControlClient? = null
        try {
            client = ControlClient(LocalControlConnection(files.controlSocket.path)) { message ->
                val text = message.parts.firstOrNull()?.text ?: return@ControlClient
                if (!text.startsWith("CIRC_BW ")) return@ControlClient
                val named = ControlText.words(text).named
                val id = named["ID"] ?: return@ControlClient
                val read = named["DELIVERED_READ"]?.toLongOrNull() ?: named["READ"]?.toLongOrNull() ?: 0L
                val written = named["DELIVERED_WRITTEN"]?.toLongOrNull() ?: named["WRITTEN"]?.toLongOrNull() ?: 0L
                val payload = read + written
                if (payload > 0) totals.merge(id, payload, Long::plus)
            }
            client.send("AUTHENTICATE " + cookie.joinToString("") { "%02x".format(it) })
            client.send("SETEVENTS CIRC_BW")

            while (true) {
                val status = client.getInfo("circuit-status")
                emit(status.lineSequence().mapNotNull { line ->
                    val circuit = Circuit.parse(line) ?: return@mapNotNull null
                    if (!circuit.carriesTraffic) return@mapNotNull null
                    val named = ControlText.words(line).named
                    ProxyCircuit(
                        id = circuit.id,
                        username = named["SOCKS_USERNAME"]?.takeIf { it.isNotEmpty() },
                        bytes = totals[circuit.id] ?: 0L,
                    )
                }.toList())
                delay(POLL_MILLIS)
            }
        } catch (_: IOException) {
            // Tor stopped, the cookie changed during a restart, or the control socket disappeared. The next
            // iteration opens a fresh connection; an empty list keeps the old rows off the screen meanwhile.
            emit(emptyList())
            delay(RETRY_MILLIS)
        } finally {
            client?.close()
        }
    }
}.flowOn(Dispatchers.IO)

private const val POLL_MILLIS = 5_000L
private const val RETRY_MILLIS = 1_000L
