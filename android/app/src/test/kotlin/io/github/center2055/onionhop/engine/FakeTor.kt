package io.github.center2055.onionhop.engine

import java.io.Closeable
import java.net.InetAddress
import java.net.ServerSocket
import java.net.Socket
import java.util.concurrent.LinkedBlockingQueue
import kotlin.concurrent.thread

/** The other end of a control connection. It answers a command with the lines that [answers] has for it. */
class FakeTor(private val answers: Map<String, String> = emptyMap()) : Closeable {
    private val near: Socket
    private val far: Socket
    val commands = LinkedBlockingQueue<String>()

    init {
        ServerSocket(0, 1, InetAddress.getLoopbackAddress()).use { server ->
            near = Socket(server.inetAddress, server.localPort)
            far = server.accept()
        }
        thread(isDaemon = true) {
            runCatching {
                far.getInputStream().bufferedReader().forEachLine { command ->
                    commands += command
                    answers[command]?.let(::print)
                }
            }
        }
    }

    val connection = object : ControlConnection {
        override val input = near.getInputStream()
        override val output = near.getOutputStream()
        override fun close() = near.close()
    }

    fun print(lines: String) = far.getOutputStream().write((lines.trimIndent().replace("\n", "\r\n") + "\r\n").toByteArray())

    override fun close() = far.close()
}
