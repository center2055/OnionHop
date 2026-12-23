package io.github.center2055.onionhop.engine

import io.github.center2055.onionhop.core.tor.NewIdentityLimit
import io.github.center2055.onionhop.core.tor.TorEvent
import kotlin.time.Duration
import kotlin.time.Duration.Companion.seconds
import kotlinx.coroutines.CoroutineStart
import kotlinx.coroutines.async
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Test

class TorControllerTest {
    private val guard = "A".repeat(40)
    private val middle = "B".repeat(40)
    private val exit = "C".repeat(40)

    private fun router(address: String) = "r nick idid digest 2038-01-01 00:00:00 $address 9001 0"

    private val answers = mapOf(
        "AUTHENTICATE 00ff" to "250 OK",
        "TAKEOWNERSHIP" to "250 OK",
        "SETEVENTS STATUS_CLIENT STATUS_GENERAL CIRC BW NETWORK_LIVENESS" to
            "250 OK\n650 STATUS_CLIENT NOTICE BOOTSTRAP PROGRESS=10 TAG=conn_done SUMMARY=\"Connected to a relay\"",
        "GETINFO status/bootstrap-phase" to
            "250-status/bootstrap-phase=NOTICE BOOTSTRAP PROGRESS=5 TAG=conn SUMMARY=\"Connecting to a relay\"\n250 OK",
        "SETCONF ExitNodes=\"{se}\"" to "250 OK",
        "RESETCONF ExitNodes" to "250 OK",
        "SIGNAL NEWNYM" to "250 OK",
        "GETINFO circuit-status" to
            "250+circuit-status=\n7 BUILT \$$guard~bridge,\$$middle~middle,\$$exit~exit PURPOSE=GENERAL\n.\n250 OK",
        "GETINFO ns/id/$guard" to "552 Unrecognized key \"ns/id/$guard\"",
        "GETINFO ns/id/$middle" to "250+ns/id/$middle=\n${router("192.0.2.1")}\ns Fast\n.\n250 OK",
        "GETINFO ns/id/$exit" to "250+ns/id/$exit=\n${router("192.0.2.2")}\ns Exit\n.\n250 OK",
        "GETINFO ip-to-country/192.0.2.1" to "250-ip-to-country/192.0.2.1=??\n250 OK",
        "GETINFO ip-to-country/192.0.2.2" to "250-ip-to-country/192.0.2.2=se\n250 OK",
    )

    private fun controlling(now: () -> Long = { 0 }, test: suspend (TorController, FakeTor) -> Unit) = runBlocking {
        val tor = FakeTor(answers)
        TorController(tor.connection, NewIdentityLimit(now)).use { test(it, tor) }
    }

    @Test fun `opens in the order Tor needs and never goes back`() = controlling { controller, tor ->
        controller.open(byteArrayOf(0, 0xff.toByte()))
        assertEquals(answers.keys.take(4), tor.commands.toList())
        assertEquals(10, controller.bootstrap.value.percent)
    }

    @Test fun `events arrive`() = controlling { controller, tor ->
        runBlocking {
            val event = async(start = CoroutineStart.UNDISPATCHED) { controller.events.first() }
            tor.print("650 STATUS_GENERAL WARN CLOCK_SKEW SKEW=-7200 SOURCE=DIRSERV:192.0.2.1:443")
            assertEquals(TorEvent.ClockSkew(-7200), event.await())
        }
    }

    @Test fun `exit country`() = controlling { controller, tor ->
        controller.setExitCountry("SE")
        controller.setExitCountry(null)
        assertEquals(listOf("SETCONF ExitNodes=\"{se}\"", "RESETCONF ExitNodes"), tor.commands.toList())
        failure<IllegalArgumentException> { controller.setExitCountry("s}") }
    }

    @Test fun `new identity tells the wait`() {
        var now = 50_000L
        controlling({ now }) { controller, _ ->
            assertEquals(Duration.ZERO, controller.newIdentity())
            now += 3_000
            assertEquals(7.seconds, controller.newIdentity())
        }
    }

    @Test fun `the route shows countries but none for a bridge`() = controlling { controller, _ ->
        assertEquals(
            listOf(RouteHop("bridge", null), RouteHop("middle", null), RouteHop("exit", "se")),
            controller.route(),
        )
    }
}
