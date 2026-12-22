package io.github.center2055.onionhop.engine

import java.io.DataInputStream
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.ServerSocket
import java.util.concurrent.CompletableFuture
import kotlin.concurrent.thread
import org.junit.Assert.assertEquals
import org.junit.Test

class MeekTunnelTest {
    @Test fun `every address leads into the tunnel`() {
        val targets = "https://reflector.example|front.example+other.example"
        val arguments = CompletableFuture<String>()
        ServerSocket(0, 1, InetAddress.getLoopbackAddress()).use { server ->
            thread(isDaemon = true) {
                server.accept().use { client ->
                    val input = DataInputStream(client.getInputStream())
                    val output = client.getOutputStream()
                    input.readFully(ByteArray(3))
                    output.write(byteArrayOf(5, 2))
                    input.readUnsignedByte()
                    val name = ByteArray(input.readUnsignedByte()).also(input::readFully)
                    input.readFully(ByteArray(input.readUnsignedByte()))
                    output.write(byteArrayOf(1, 0))
                    input.readFully(ByteArray(10))
                    output.write(byteArrayOf(5, 0, 0, 1, 0, 0, 0, 0, 0, 0))
                    arguments.complete(String(name))
                    output.write(input.read())
                }
            }
            MeekTunnel(server.localPort).socketFactory(targets).createSocket().use { socket ->
                socket.connect(InetSocketAddress.createUnresolved("bridges.example", 443), 5_000)
                socket.getOutputStream().write(42)
                assertEquals(42, socket.getInputStream().read())
            }
        }
        assertEquals("targets=$targets", arguments.get())
    }
}
