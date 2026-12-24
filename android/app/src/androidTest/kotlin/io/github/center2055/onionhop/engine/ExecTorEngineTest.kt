package io.github.center2055.onionhop.engine

import android.system.Os
import android.system.OsConstants
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import io.github.center2055.onionhop.core.Attempt
import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.core.tor.torVersionNumber
import io.github.center2055.onionhop.net.LOOPBACK
import java.io.File
import java.io.IOException
import java.net.InetAddress
import java.net.ServerSocket
import java.util.Collections
import kotlin.time.Duration
import kotlinx.coroutines.delay
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith

/** Runs the real Tor, but never lets it reach the network. */
@RunWith(AndroidJUnit4::class)
class ExecTorEngineTest {
    private val log = Collections.synchronizedList(mutableListOf<String>())
    private val context = InstrumentationRegistry.getInstrumentation().targetContext
    private val engine = ExecTorEngine(context, log::add)
    private val direct = Attempt(Transport.DIRECT, emptyList(), budgetMillis = 10_000)

    private fun bridge(raw: String, transport: Transport = Transport.OBFS4) = Attempt(
        transport,
        listOf(BridgeLine(raw, transport, "192.0.2.1", 443, null, emptyMap())),
        budgetMillis = 10_000,
    )

    private fun freePort() = ServerSocket(0, 1, LOOPBACK).use { it.localPort }

    /** The ids of the app's children. Android shows an app no other processes than its own. */
    private fun children(): List<Int> = File("/proc").listFiles().orEmpty().mapNotNull { entry ->
        val pid = entry.name.toIntOrNull() ?: return@mapNotNull null
        val program = try {
            File(entry, "cmdline").readText().substringBefore('\u0000')
        } catch (_: IOException) {
            return@mapNotNull null
        }
        pid.takeIf { program.endsWith("/libTor.so") || program.endsWith("/libLyrebird.so") }
    }

    private suspend fun startOffline() = engine.start(direct, freePort(), networkEnabled = false)

    @After fun nothingIsLeft() = runBlocking { awaitNoChildren() }

    /** Not at once: if Tor trips over its own threads while it ends, Android looks at it for a moment. */
    private suspend fun awaitNoChildren() = withTimeout(5_000) { while (children().isNotEmpty()) delay(50) }

    @Test fun torFitsThisDevice() = runBlocking {
        assertTrue(torVersionNumber(engine.checkBinary())!!.startsWith("0.4."))
    }

    @Test fun answersAfterAuthentication() = runBlocking {
        val session = startOffline()
        try {
            assertEquals(0, session.bootstrap.value.percent)
            session.setExitCountry("se")
            session.setExitCountry(null)
            assertEquals(Duration.ZERO, session.newIdentity())
            assertTrue(session.newIdentity() > Duration.ZERO)
            assertEquals(emptyList<RouteHop>(), session.route())
            assertEquals(emptyList<RouteHop>(), session.routeFrom("192.0.2.1", session.circuitsTo("example.org:443")))
        } finally {
            session.stop()
        }
        session.awaitExit() // The code says nothing: Tor sometimes trips over its own threads after it has cleaned up.
        assertThrows(IOException::class.java) { runBlocking { session.newIdentity() } }
        Unit
    }

    @Test fun reportsWhenTorIsKilled() = runBlocking {
        val session = startOffline()
        Os.kill(children().single(), OsConstants.SIGKILL)
        assertEquals(128 + OsConstants.SIGKILL, withTimeout(5_000) { session.awaitExit() })
        session.stop()
    }

    @Test fun startsAndStopsTwentyTimes() = runBlocking {
        repeat(20) {
            val session = startOffline()
            assertEquals(1, children().size)
            session.stop()
            awaitNoChildren()
        }
    }

    @Test fun aNewStartReplacesTheOldTor() = runBlocking {
        val first = startOffline()
        val second = startOffline()
        first.awaitExit()
        assertEquals(1, children().size)
        second.stop()
    }

    @Test fun lyrebirdEndsWithTor() = runBlocking {
        val session = engine.start(bridge("obfs4 192.0.2.1:443 ${"A".repeat(40)} cert=${"A".repeat(70)} iat-mode=0"), freePort())
        withTimeout(10_000) { while (children().size < 2) delay(50) }
        session.stop()
        awaitNoChildren()
    }

    @Test fun vanillaBridgesNeedNoLyrebird() = runBlocking {
        val vanilla = bridge("192.0.2.1:443 ${"A".repeat(40)}", Transport.VANILLA)
        val session = engine.start(vanilla, freePort(), networkEnabled = false)
        assertEquals(1, children().size)
        session.stop()
        awaitNoChildren()
    }

    @Test fun aRefusedConfigurationSaysWhyWithoutTheBridge() {
        val refusal = assertThrows(TorStartException.ConfigRefused::class.java) {
            runBlocking { engine.start(bridge("obfs4 192.0.2.300:443 cert=secret"), freePort()) }
        }
        assertTrue(refusal.log.any { "Bridge line did not parse" in it })
        assertFalse((refusal.log + log).any { "192.0.2" in it || "secret" in it })
    }

    @Test fun aTakenPortIsReported() {
        ServerSocket(0, 1, InetAddress.getByName("127.0.0.1")).use { taken ->
            val refusal = assertThrows(TorStartException.PortInUse::class.java) {
                runBlocking { engine.start(bridge("obfs4 192.0.2.1:443 cert=x"), taken.localPort) }
            }
            assertEquals(taken.localPort, refusal.port)
        }
    }

    @Test fun anAttemptWithoutItsBridgesNeverBecomesDirectTor() {
        assertThrows(IllegalArgumentException::class.java) {
            runBlocking { engine.start(Attempt(Transport.OBFS4, emptyList(), 10_000), freePort()) }
        }
    }

    @Test fun lyrebirdOffersMeek() = runBlocking {
        LyrebirdTransport(context, log::add).withMeek { assertEquals(1, children().size) }
    }
}
