package io.github.center2055.onionhop.engine

import io.github.center2055.onionhop.core.tor.ControlMessage
import java.io.IOException
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.TimeUnit
import kotlinx.coroutines.CoroutineStart
import kotlinx.coroutines.async
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertThrows
import org.junit.Test

class ControlClientTest {
    private val events = LinkedBlockingQueue<ControlMessage>()
    private fun client(tor: FakeTor) = ControlClient(tor.connection) { events += it }
    private fun nextCommand(tor: FakeTor) = tor.commands.poll(5, TimeUnit.SECONDS)

    @Test fun `answers and events are told apart`() = runBlocking {
        val tor = FakeTor(mapOf("GETINFO version" to "650 BW 1 2\n250-version=0.4.9.18\n250 OK\n650 BW 3 4"))
        client(tor).use {
            assertEquals("0.4.9.18", it.getInfo("version"))
            assertEquals("BW 1 2", events.poll(5, TimeUnit.SECONDS)?.parts?.single()?.text)
            assertEquals("BW 3 4", events.poll(5, TimeUnit.SECONDS)?.parts?.single()?.text)
        }
    }

    @Test fun `the answer to a cancelled command goes to nobody else`() = runBlocking {
        val tor = FakeTor()
        client(tor).use { client ->
            val cancelled = launch { client.send("GETINFO version") }
            assertEquals("GETINFO version", withYield { nextCommand(tor) })
            cancelled.cancelAndJoin()
            val pid = async(start = CoroutineStart.UNDISPATCHED) { client.getInfo("process/pid") }
            assertEquals("GETINFO process/pid", withYield { nextCommand(tor) })
            tor.print("250-version=0.4.9.18\n250 OK\n250-process/pid=7\n250 OK")
            assertEquals("7", pid.await())
        }
    }

    @Test fun `a refusal names the command but not its arguments`() = runBlocking {
        val tor = FakeTor(mapOf("AUTHENTICATE 00ff" to "515 Authentication failed: Wrong length on authentication cookie."))
        client(tor).use { client ->
            val refusal = failure<ControlCommandException> { client.send("AUTHENTICATE 00ff") }
            assertEquals(515, refusal.status)
            assertFalse("00ff" in refusal.message!!)
        }
    }

    @Test fun `when Tor goes away nobody waits`() = runBlocking {
        val tor = FakeTor()
        client(tor).use { client ->
            val waiting = async { runCatching { client.send("GETINFO version") } }
            withYield { nextCommand(tor) }
            tor.close()
            assertEquals(true, waiting.await().exceptionOrNull() is IOException)
            failure<IOException> { client.send("GETINFO version") }
        }
        Unit
    }

    @Test fun `one command cannot hold two`() {
        client(FakeTor()).use { client ->
            assertThrows(IllegalArgumentException::class.java) { runBlocking { client.send("GETINFO version\r\nSIGNAL HALT") } }
        }
    }
}
