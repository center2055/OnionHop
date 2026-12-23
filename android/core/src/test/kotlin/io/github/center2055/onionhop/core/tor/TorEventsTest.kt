package io.github.center2055.onionhop.core.tor

import io.github.center2055.onionhop.core.Bootstrap
import org.junit.Assert.assertEquals
import org.junit.Test

/** The lines have the exact form of the format strings in Tor 0.4.9.18 (control_bootstrap.c, control_events.c). */
class TorEventsTest {
    private fun events(line: String) = TorEvents.parse(ControlMessageParser().feed("650 $line")!!)

    @Test fun `progress`() = assertEquals(
        listOf(TorEvent.Bootstrapping(Bootstrap(25, "requesting_status", "Asking for networkstatus consensus"))),
        events("""STATUS_CLIENT NOTICE BOOTSTRAP PROGRESS=25 TAG=requesting_status SUMMARY="Asking for networkstatus consensus""""),
    )

    @Test fun `the answer to a question has the same form`() = assertEquals(
        listOf(TorEvent.Bootstrapping(Bootstrap(100, "done", "Done"))),
        TorEvents.clientStatus("""NOTICE BOOTSTRAP PROGRESS=100 TAG=done SUMMARY="Done""""),
    )

    @Test fun `a warning does not show the bridge`() = assertEquals(
        listOf(
            TorEvent.Bootstrapping(
                Bootstrap(5, "conn", "Connecting to a relay", "No route to [ip]", "NOROUTE"),
            ),
        ),
        events(
            """STATUS_CLIENT WARN BOOTSTRAP PROGRESS=5 TAG=conn SUMMARY="Connecting to a relay" WARNING="No route to 192.0.2.1:443" """ +
                """REASON=NOROUTE COUNT=10 RECOMMENDATION=warn HOSTID="0123456789ABCDEF0123456789ABCDEF01234567" HOSTADDR="192.0.2.1:443"""",
        ),
    )

    @Test fun `a wrong clock from both sources`() {
        assertEquals(
            listOf(TorEvent.ClockSkew(-10800)),
            events("STATUS_GENERAL WARN CLOCK_SKEW SKEW=-10800 SOURCE=DIRSERV:192.0.2.1:443"),
        )
        val warning = """STATUS_CLIENT WARN BOOTSTRAP PROGRESS=14 TAG=handshake SUMMARY="Handshaking with a relay" """ +
            """WARNING="Clock skew -10800 in NETINFO cell from OR" REASON=CLOCK_SKEW COUNT=1 RECOMMENDATION=warn HOSTID="?" HOSTADDR="?""""
        assertEquals(
            listOf(
                TorEvent.Bootstrapping(
                    Bootstrap(14, "handshake", "Handshaking with a relay", "Clock skew -10800 in NETINFO cell from OR", "CLOCK_SKEW"),
                ),
                TorEvent.ClockSkew(null),
            ),
            events(warning),
        )
    }

    @Test fun `circuits and network`() {
        assertEquals(listOf(TorEvent.CircuitEstablished), events("STATUS_CLIENT NOTICE CIRCUIT_ESTABLISHED"))
        assertEquals(
            listOf(TorEvent.CircuitNotEstablished("CLOCK_JUMPED")),
            events("STATUS_CLIENT NOTICE CIRCUIT_NOT_ESTABLISHED REASON=CLOCK_JUMPED"),
        )
        assertEquals(listOf(TorEvent.NotEnoughDirInfo), events("STATUS_CLIENT NOTICE NOT_ENOUGH_DIR_INFO"))
        assertEquals(listOf(TorEvent.NetworkLiveness(true)), events("NETWORK_LIVENESS UP"))
        assertEquals(listOf(TorEvent.NetworkLiveness(false)), events("NETWORK_LIVENESS DOWN"))
        assertEquals(listOf(TorEvent.Bandwidth(498, 543)), events("BW 498 543"))
    }

    @Test fun `unknown and broken events are skipped`() {
        listOf(
            "STATUS_CLIENT NOTICE ENOUGH_DIR_INFO", "STATUS_GENERAL NOTICE CLOCK_JUMPED TIME=300", "STATUS_CLIENT", "BW", "BW a b",
            "CIRC", "NEWCONSENSUS", "STATUS_CLIENT NOTICE BOOTSTRAP PROGRESS=x",
        ).forEach { assertEquals(it, emptyList<TorEvent>(), events(it)) }
    }
}
