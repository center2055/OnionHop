package io.github.center2055.onionhop.engine

import io.github.center2055.onionhop.core.text.LogRedactor
import io.github.center2055.onionhop.core.tor.ControlMessage
import io.github.center2055.onionhop.core.tor.ControlMessageParser
import java.io.Closeable
import java.io.IOException
import kotlin.concurrent.thread
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull

/** Tor refused a command. The message names the command without its arguments, which can hold secrets. */
class ControlCommandException(command: String, val status: Int, answer: String) :
    IOException("Tor refused $command: $status ${LogRedactor.redact(answer)}")

/**
 * Sends commands to Tor and gives each the answer that belongs to it. Tor answers in order, so an answer whose caller
 * has given up is still counted. [onEvent] is called on the reading thread, in the order of Tor's events.
 */
class ControlClient(
    private val connection: ControlConnection,
    private val io: CoroutineDispatcher = Dispatchers.IO,
    private val onEvent: (ControlMessage) -> Unit,
) : Closeable {
    private val waiting = ArrayDeque<CompletableDeferred<ControlMessage>>()
    private var ended: IOException? = null

    init {
        thread(name = "tor control", isDaemon = true) {
            val reason = try {
                read()
                IOException("Tor closed the control connection")
            } catch (e: IOException) {
                e
            }
            end(reason)
        }
    }

    /** Fails with [ControlCommandException] if Tor refuses and with another [IOException] if it does not answer. */
    suspend fun send(command: String): ControlMessage {
        require(command.none(Char::isISOControl)) { "A control character in a command" }
        val name = command.substringBefore(' ')
        val answer = CompletableDeferred<ControlMessage>()
        withContext(io) { write(command, answer) }
        val message = withTimeoutOrNull(ANSWER_TIMEOUT_MILLIS) { answer.await() }
            ?: throw IOException("Tor did not answer $name")
        if (!message.isOk) throw ControlCommandException(name, message.status, message.parts.last().text)
        return message
    }

    /** One value of GETINFO. */
    suspend fun getInfo(key: String): String =
        send("GETINFO $key").value(key) ?: throw IOException("Tor answered GETINFO without the value")

    override fun close() = connection.close()

    private fun write(command: String, answer: CompletableDeferred<ControlMessage>) = synchronized(waiting) {
        ended?.let { throw it }
        waiting += answer
        connection.output.run {
            write("$command\r\n".toByteArray())
            flush()
        }
    }

    private fun read() {
        val parser = ControlMessageParser()
        connection.input.bufferedReader().forEachLine { line ->
            val message = parser.feed(line) ?: return@forEachLine
            if (message.isEvent) onEvent(message) else nextWaiting()?.complete(message)
        }
    }

    private fun nextWaiting() = synchronized(waiting) { waiting.removeFirstOrNull() }

    private fun end(reason: IOException) {
        connection.close()
        val abandoned = synchronized(waiting) {
            ended = reason
            waiting.toList().also { waiting.clear() }
        }
        abandoned.forEach { it.completeExceptionally(reason) }
    }

    private companion object {
        const val ANSWER_TIMEOUT_MILLIS = 5_000L
    }
}
