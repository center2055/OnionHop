package io.github.center2055.onionhop.connect

import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.core.bridge.FrontCheck
import io.github.center2055.onionhop.core.bridge.isPublicInternet
import java.io.IOException
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.Socket
import java.net.URI
import java.security.SecureRandom
import java.security.cert.CertificateExpiredException
import java.security.cert.CertificateNotYetValidException
import java.util.Base64
import java.util.concurrent.Executor
import javax.net.ssl.HttpsURLConnection
import javax.net.ssl.SNIHostName
import javax.net.ssl.SSLException
import javax.net.ssl.SSLSocket
import javax.net.ssl.SSLSocketFactory
import kotlin.coroutines.resume
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.asExecutor
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.sync.Semaphore
import kotlinx.coroutines.sync.withPermit
import kotlinx.coroutines.withTimeoutOrNull

/** Finds out whether a server answers on this network, by going there without Tor. */
internal interface ServerCheck {
    /** Milliseconds until the server answered, or null if it did not. */
    suspend fun connects(host: String, port: Int): Long?

    /** As [connects], but only if there really is a bridge behind the website. */
    suspend fun acceptsWebtunnel(line: BridgeLine): Long?

    /**
     * Whether the content network behind the front passes requests on. A handshake alone does not tell.
     * [onWrongDate] is called if the front's certificate is not valid today, as far as this phone's clock knows.
     */
    suspend fun forwards(check: FrontCheck, onWrongDate: () -> Unit): Boolean

    suspend fun hasTls(host: String): Boolean
}

/**
 * Contacts servers the way the bridge helper would, and checks certificates like it does. This app is outside its
 * own VPN, so plain sockets use the phone's real network.
 */
internal class SocketServerCheck(private val executor: Executor = Dispatchers.IO.asExecutor()) : ServerCheck {
    private val sockets = Semaphore(MAX_SOCKETS)

    override suspend fun connects(host: String, port: Int): Long? = timed(LINE_LIMIT_MILLIS) { it.connect(host, port) }

    override suspend fun acceptsWebtunnel(line: BridgeLine): Long? = timed(LINE_LIMIT_MILLIS) { connection ->
        val url = URI(line.args.getValue("url"))
        val address = line.args["addr"]
        val port = if (url.port == -1) HTTPS_PORT else url.port
        val socket = if (address == null) {
            connection.connect(url.host, port)
        } else {
            connection.connect(address.substringBeforeLast(':'), address.substringAfterLast(':').toInt())
        }
        val shownName = (line.args["sni-imitation"] ?: line.args["servername"])?.substringBefore(',') ?: url.host
        val status = connection.secure(socket, url.host, shownName).request(
            url.rawPath.ifEmpty { "/" } + url.rawQuery?.let { "?$it" }.orEmpty(),
            url.host,
            "Connection: Upgrade",
            "Upgrade: websocket",
            "Sec-WebSocket-Key: ${webSocketKey()}",
            "Sec-WebSocket-Version: 13",
        )
        if (status != SWITCHING_PROTOCOLS) throw IOException("status $status")
    }

    override suspend fun forwards(check: FrontCheck, onWrongDate: () -> Unit): Boolean =
        timed(FRONT_LIMIT_MILLIS) { connection ->
            val socket = connection.connect(check.front, HTTPS_PORT)
            val tls = try {
                connection.secure(socket, check.front)
            } catch (e: SSLException) {
                if (e.isAboutDate()) onWrongDate()
                throw e
            }
            val status = tls.request("/", check.host, "Connection: close")
            if (status != OK) throw IOException("status $status")
        } != null

    override suspend fun hasTls(host: String): Boolean = timed(FRONT_LIMIT_MILLIS) { connection ->
        connection.secure(connection.connect(host, HTTPS_PORT), host)
    } != null

    /** Looking up a name cannot be interrupted, so a caller that gives up leaves the thread behind and goes on. */
    private suspend fun timed(limitMillis: Long, check: (Connection) -> Unit): Long? = sockets.withPermit {
        withTimeoutOrNull(limitMillis) {
            suspendCancellableCoroutine { waiting ->
                val connection = Connection(limitMillis.toInt())
                waiting.invokeOnCancellation { executor.execute(connection::close) }
                executor.execute {
                    val started = System.nanoTime()
                    val answered = connection.use { runCatching { check(it) }.isSuccess }
                    waiting.resume(if (answered) (System.nanoTime() - started) / NANOS_PER_MILLI else null)
                }
            }
        }
    }

    private class Connection(private val limitMillis: Int) : AutoCloseable {
        private var socket: Socket? = null
        private var closed = false

        fun connect(host: String, port: Int): Socket {
            val address = InetAddress.getAllByName(host.removeSurrounding("[", "]")).first()
            // Censors answer with private addresses, and nobody's home network should be contacted because of it.
            if (!address.isPublicInternet()) throw IOException("not a public address")
            return open().apply { connect(InetSocketAddress(address, port), limitMillis) }
        }

        /** [shownName] is what the provider sees; the certificate has to belong to [host]. */
        fun secure(socket: Socket, host: String, shownName: String = host): SSLSocket {
            val factory = SSLSocketFactory.getDefault() as SSLSocketFactory
            val tls = factory.createSocket(socket, shownName, socket.port, true) as SSLSocket
            tls.sslParameters = tls.sslParameters.apply { serverNames = listOf(SNIHostName(shownName)) }
            tls.startHandshake()
            if (!HttpsURLConnection.getDefaultHostnameVerifier().verify(host, tls.session)) throw IOException("wrong certificate")
            return tls
        }

        @Synchronized
        private fun open(): Socket {
            if (closed) throw IOException("cancelled")
            return Socket().apply { soTimeout = limitMillis }.also { socket = it }
        }

        @Synchronized
        override fun close() {
            closed = true
            socket?.close()
        }
    }

    private companion object {
        const val MAX_SOCKETS = 8
        const val LINE_LIMIT_MILLIS = 3_000L
        const val FRONT_LIMIT_MILLIS = 4_000L
        const val HTTPS_PORT = 443
        const val OK = 200
        const val SWITCHING_PROTOCOLS = 101
        const val NANOS_PER_MILLI = 1_000_000L
    }
}

internal fun Throwable.isAboutDate(): Boolean =
    generateSequence(this) { it.cause }.any { it is CertificateExpiredException || it is CertificateNotYetValidException }

/** Sends a GET request and returns the status code of the answer. */
private fun Socket.request(path: String, host: String, vararg headers: String): Int {
    val lines = listOf("GET $path HTTP/1.1", "Host: $host", "User-Agent: Mozilla/5.0") + headers
    getOutputStream().write(lines.joinToString("\r\n", postfix = "\r\n\r\n").toByteArray())
    val status = getInputStream().bufferedReader().readLine() ?: throw IOException("no answer")
    return status.split(' ').getOrNull(1)?.toIntOrNull() ?: throw IOException("not HTTP")
}

private fun webSocketKey(): String =
    Base64.getEncoder().encodeToString(ByteArray(16).also(SecureRandom()::nextBytes))
