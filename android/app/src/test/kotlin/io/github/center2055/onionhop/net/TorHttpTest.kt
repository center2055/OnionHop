package io.github.center2055.onionhop.net

import java.io.DataInputStream
import java.io.IOException
import java.net.InetAddress
import java.net.ServerSocket
import java.util.concurrent.CompletableFuture
import java.util.concurrent.TimeUnit
import kotlin.concurrent.thread
import kotlinx.coroutines.delay
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertThrows
import org.junit.Test

class TorHttpTest {
    /** The name must reach Tor unresolved, or the provider would see it in a DNS question. */
    @Test
    fun `sends the host name to the SOCKS port`() {
        ServerSocket(0, 1, InetAddress.getLoopbackAddress()).use { server ->
            val askedFor = CompletableFuture<String>()
            thread { runCatching { answerOnce(server, askedFor) }.onFailure(askedFor::completeExceptionally) }

            val answer = runBlocking { TorHttp(server.localPort).get("http://example.invalid/") { it.body.string() } }

            assertEquals("ok", answer)
            assertEquals("example.invalid:80", askedFor.get(5, TimeUnit.SECONDS))
        }
    }

    @Test
    fun `fails without Tor instead of going direct`() {
        val closedPort = ServerSocket(0, 1, InetAddress.getLoopbackAddress()).use { it.localPort }
        assertThrows(IOException::class.java) {
            runBlocking { TorHttp(closedPort).get("http://127.0.0.1/") { it.code } }
        }
    }

    @Test
    fun `reads the exit address and nothing else`() {
        assertEquals("192.0.2.1", parseExitIp("""{"IsTor":true,"IP":"192.0.2.1"}"""))
        assertEquals("2001:db8::1", parseExitIp("""{"IP":"2001:db8::1"}"""))
        assertNull(parseExitIp("""{"IP":"1.1.1.1\r\nSIGNAL HALT"}"""))
        assertNull(parseExitIp("<html>blocked</html>"))
    }

    /** Tor can only tell the circuit of a connection that is still there. */
    @Test
    fun `the exit lookup lets Tor be asked while its request is open`() {
        ServerSocket(0, 1, InetAddress.getLoopbackAddress()).use { server ->
            val closed = CompletableFuture<Unit>()
            thread {
                runCatching { answerOnce(server, CompletableFuture(), """{"IP":"192.0.2.1"}""", closed) }
                    .onFailure(closed::completeExceptionally)
            }
            var asked: String? = null

            val ip = runBlocking {
                TorProjectExitLookup("http://example.invalid/").exitIp(server.localPort) {
                    asked = it
                    delay(100) // long enough to see it if the connection was closed already
                    assertFalse(closed.isDone)
                }
            }

            assertEquals("192.0.2.1", ip)
            assertEquals("example.invalid:80", asked)
            closed.get(5, TimeUnit.SECONDS)
        }
    }

    /** A SOCKS5 server that accepts one connection and plays the website itself. [closed]: the app has hung up. */
    private fun answerOnce(
        server: ServerSocket,
        askedFor: CompletableFuture<String>,
        answer: String = "ok",
        closed: CompletableFuture<Unit>? = null,
    ) = server.accept().use { socket ->
        val input = DataInputStream(socket.getInputStream())
        val output = socket.getOutputStream()
        input.readByte()
        input.skipNBytes(input.readByte().toLong())
        output.write(byteArrayOf(5, 0))

        input.skipNBytes(3)
        check(input.readByte().toInt() == DOMAIN_NAME) { "the name was resolved locally" }
        val name = ByteArray(input.readUnsignedByte()).also(input::readFully).decodeToString()
        askedFor.complete("$name:${input.readUnsignedShort()}")
        output.write(byteArrayOf(5, 0, 0, 1, 127, 0, 0, 1, 0, 0))

        val request = input.bufferedReader()
        while (request.readLine().isNotEmpty()) Unit
        output.write("HTTP/1.1 200 OK\r\nContent-Length: ${answer.length}\r\n\r\n$answer".toByteArray())
        output.flush()
        closed?.run {
            request.read()
            complete(Unit)
        }
    }

    private companion object {
        const val DOMAIN_NAME = 3
    }
}
