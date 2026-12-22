package io.github.center2055.onionhop.net

import io.github.center2055.onionhop.engine.MeekTunnel
import io.github.center2055.onionhop.engine.failure
import java.io.DataInputStream
import java.io.IOException
import java.net.InetAddress
import java.net.ServerSocket
import java.util.concurrent.CompletableFuture
import kotlin.concurrent.thread
import kotlinx.coroutines.runBlocking
import okhttp3.Request
import org.junit.Assert.assertEquals
import org.junit.Test

class MeekHttpTest {
    /** A name that nobody can look up shows that nobody tries. */
    @Test
    fun `sends the request into the tunnel and looks up no name`() = withMeek("HTTP/1.1 200 OK", "four") { http, seen ->
        assertEquals("four", http.fetch(request, maxBytes = 4).text)
        assertEquals("GET /x HTTP/1.1", seen.get())
    }

    @Test
    fun `refuses an answer that is too long or no success`() {
        withMeek("HTTP/1.1 200 OK", "four") { http, _ -> failure<IOException> { http.fetch(request, maxBytes = 3) } }
        withMeek("HTTP/1.1 302 Found\r\nLocation: http://other.invalid/", "") { http, _ ->
            failure<IOException> { http.fetch(request, maxBytes = 9) }
        }
    }

    private val request = Request.Builder().url("http://bridges.invalid/x").build()

    /** Plays meek and the service behind it for one connection. */
    private fun withMeek(head: String, body: String, test: suspend (MeekHttp, CompletableFuture<String>) -> Unit) {
        ServerSocket(0, 1, InetAddress.getLoopbackAddress()).use { server ->
            val seen = CompletableFuture<String>()
            thread(isDaemon = true) {
                server.accept().use { client ->
                    val input = DataInputStream(client.getInputStream())
                    val output = client.getOutputStream()
                    input.readFully(ByteArray(3))
                    output.write(byteArrayOf(5, 2))
                    input.readUnsignedByte()
                    repeat(2) { input.readFully(ByteArray(input.readUnsignedByte())) }
                    output.write(byteArrayOf(1, 0))
                    input.readFully(ByteArray(10))
                    output.write(byteArrayOf(5, 0, 0, 1, 0, 0, 0, 0, 0, 0))
                    val request = input.bufferedReader()
                    seen.complete(request.readLine())
                    while (request.readLine().isNotEmpty()) Unit
                    output.write("$head\r\nContent-Length: ${body.length}\r\n\r\n$body".toByteArray())
                }
            }
            runBlocking { test(MeekHttp(MeekTunnel(server.localPort), "https://cdn.example|front.example"), seen) }
        }
    }
}
