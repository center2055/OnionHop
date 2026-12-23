package io.github.center2055.onionhop.engine

import android.content.Context
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.core.text.LogRedactor
import io.github.center2055.onionhop.core.tor.PtCredentials
import io.github.center2055.onionhop.core.tor.PtMessage
import io.github.center2055.onionhop.core.tor.PtSocks
import io.github.center2055.onionhop.net.LOOPBACK
import java.io.File
import java.io.IOException
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.Socket
import java.net.SocketAddress
import javax.net.SocketFactory
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.selects.select
import kotlinx.coroutines.withTimeoutOrNull

/**
 * Runs lyrebird without Tor, to reach the Tor Project's bridge service from a network that blocks it. meek hides the
 * connection behind a large website, and what goes through it is still encrypted for the bridge service only.
 */
class LyrebirdTransport(
    context: Context,
    private val onLog: (String) -> Unit,
    io: CoroutineDispatcher = Dispatchers.IO,
) {
    private val runner = ProcessRunner(context, io)
    private val stateDirectory = File(context.noBackupFilesDir, "lyrebird")

    /** Runs [block] while meek is there, and stops it afterwards. Fails with [IOException] if it does not start. */
    suspend fun <T> withMeek(block: suspend (MeekTunnel) -> T): T {
        val transport = Transport.MEEK.id
        val ready = CompletableDeferred<Int>()
        var port: Int? = null
        val process = runner.start(LYREBIRD, emptyList(), environment(transport)) { line ->
            when (val message = PtMessage.parse(line)) {
                is PtMessage.Listening -> if (message.transport == transport) port = message.port
                is PtMessage.Failed -> ready.completeExceptionally(IOException(LogRedactor.redact(message.text)))
                PtMessage.Ready ->
                    port?.let(ready::complete) ?: ready.completeExceptionally(IOException("No $transport"))
                null -> if (!line.startsWith(EVERY_REQUEST)) onLog(LogRedactor.redact(line))
            }
        }
        try {
            return block(MeekTunnel(awaitPort(process, ready)))
        } finally {
            process.stop { process.closeInput() }
        }
    }

    private suspend fun awaitPort(process: RunningProcess, ready: CompletableDeferred<Int>): Int =
        withTimeoutOrNull(START_TIMEOUT_MILLIS) {
            select {
                ready.onAwait { it }
                process.exit.onAwait { throw IOException("lyrebird ended with $it") }
            }
        } ?: throw IOException("lyrebird did not start in time")

    private fun environment(transport: String) = mapOf(
        "TOR_PT_MANAGED_TRANSPORT_VER" to "1",
        "TOR_PT_CLIENT_TRANSPORTS" to transport,
        "TOR_PT_STATE_LOCATION" to stateDirectory.path,
        // Otherwise lyrebird ends together with the thread that started it.
        "TOR_PT_EXIT_ON_STDIN_CLOSE" to "1",
    )

    private companion object {
        const val LYREBIRD = "libLyrebird.so"
        const val START_TIMEOUT_MILLIS = 10_000L

        /** meek reports each of its many small requests at this level. */
        const val EVERY_REQUEST = "LOG SEVERITY=info"
    }
}

/** meek, listening on [port] of this phone. */
class MeekTunnel(private val port: Int) {
    /**
     * Sockets that end up at the service behind [targets], whatever address they are told to connect to. [targets] is
     * lyrebird's list, "url|front+front". A client that uses this must not look up host names itself.
     */
    fun socketFactory(targets: String): SocketFactory =
        MeekSocketFactory(port, PtCredentials.of(mapOf("targets" to targets)))
}

private class MeekSocketFactory(meekPort: Int, private val credentials: PtCredentials) : SocketFactory() {
    private val meek = InetSocketAddress(LOOPBACK, meekPort)

    override fun createSocket(): Socket = object : Socket() {
        override fun connect(endpoint: SocketAddress?, timeout: Int) {
            super.connect(meek, timeout)
            PtSocks.connect(getInputStream(), getOutputStream(), credentials)
        }
    }

    override fun createSocket(host: String?, port: Int): Socket = connected()
    override fun createSocket(host: InetAddress?, port: Int): Socket = connected()
    override fun createSocket(host: String?, port: Int, localHost: InetAddress?, localPort: Int): Socket = connected()
    override fun createSocket(host: InetAddress?, port: Int, localHost: InetAddress?, localPort: Int): Socket = connected()

    private fun connected() = createSocket().apply { connect(null, 0) }
}
