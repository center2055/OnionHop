package io.github.center2055.onionhop.core.tor

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** The lines have the exact form of circuit_describe_status_for_controller in Tor 0.4.9.18. */
class CircuitTest {
    private val a = "A".repeat(40)
    private val b = "B".repeat(40)
    private val c = "C".repeat(40)
    private val path = "\$$a~guard,\$$b~middle,\$$c~exit"
    private val created = "TIME_CREATED=2026-12-22T22:01:25.123456"

    private fun circuit(line: String) = Circuit.parse(line)!!

    @Test fun `a finished circuit`() {
        val circuit = circuit("12 BUILT $path BUILD_FLAGS=NEED_CAPACITY,NEED_UPTIME PURPOSE=GENERAL $created")
        assertEquals("12", circuit.id)
        assertEquals(listOf(Relay(a, "guard"), Relay(b, "middle"), Relay(c, "exit")), circuit.path)
        assertEquals(setOf("NEED_CAPACITY", "NEED_UPTIME"), circuit.flags)
        assertTrue(circuit.carriesTraffic)
    }

    @Test fun `launched and closed`() {
        val launched = circuit("3 LAUNCHED BUILD_FLAGS=NEED_CAPACITY PURPOSE=GENERAL $created")
        assertEquals(emptyList<Relay>(), launched.path)
        assertFalse(launched.carriesTraffic)
        assertEquals("TIMEOUT", circuit("3 FAILED \$$a~guard PURPOSE=GENERAL $created REASON=TIMEOUT").reason)
    }

    @Test fun `circuits that never carry ordinary traffic`() {
        listOf(
            "1 BUILT \$$a~guard BUILD_FLAGS=ONEHOP_TUNNEL,IS_INTERNAL,NEED_CAPACITY PURPOSE=GENERAL $created",
            "2 BUILT $path BUILD_FLAGS=IS_INTERNAL,NEED_CAPACITY PURPOSE=GENERAL $created",
            "3 BUILT $path PURPOSE=CONFLUX_UNLINKED $created",
            "4 EXTENDED $path PURPOSE=GENERAL $created",
            "5 BUILT $path PURPOSE=HS_CLIENT_REND HS_STATE=HSCR_JOINED $created",
        ).forEach { assertFalse(it, circuit(it).carriesTraffic) }
    }

    @Test fun `the newest usable circuit comes first`() {
        val status = """
            9 BUILT $path BUILD_FLAGS=NEED_CAPACITY PURPOSE=GENERAL $created
            10 BUILT $path BUILD_FLAGS=NEED_CAPACITY PURPOSE=CONFLUX_LINKED $created
            11 LAUNCHED BUILD_FLAGS=NEED_CAPACITY PURPOSE=GENERAL $created
        """.trimIndent()
        assertEquals(listOf("10", "9"), Circuit.parseAll(status).forTraffic().map { it.id })
        assertEquals(emptyList<Circuit>(), Circuit.parseAll("").forTraffic())
    }

    /** The lines have the form of getinfo_helper_events in Tor 0.4.9. */
    @Test fun `circuits of open connections to one server`() {
        val status = """
            20 SUCCEEDED 9 example.org:443
            21 SUCCEEDED 12 check.example.org:443
            22 SENTCONNECT 13 check.example.org:443
            23 NEW 0 check.example.org:443
            24 SUCCEEDED 14 check.example.org:80
        """.trimIndent()
        assertEquals(setOf("12"), circuitsTo("check.example.org:443", status))
        assertEquals(emptySet<String>(), circuitsTo("check.example.org:443", ""))
    }

    @Test fun `broken lines`() {
        listOf("", "12", "12 BUILT not-a-relay PURPOSE=GENERAL").forEach { assertNull(it, Circuit.parse(it)) }
    }

    /** The first line has the form of fmt_routerstatus.c with NS_CONTROL_PORT. */
    @Test fun `address of a relay`() {
        val status = "r nick AAAAAAAAAAAAAAAAAAAAAAAAAAA BBBBBBBBBBBBBBBBBBBBBBBBBBB 2038-01-01 00:00:00 192.0.2.9 9001 0\n" +
            "s Exit Fast Running Valid\nw Bandwidth=1000"
        assertEquals("192.0.2.9", relayAddress(status))
        assertNull(relayAddress(""))
    }
}
