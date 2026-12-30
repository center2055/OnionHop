package io.github.center2055.onionhop.core.tor

import org.junit.Assert.assertEquals
import org.junit.Test

class TorStartTest {
    private fun cause(vararg output: String) = TorExitCause.of(output.toList())

    /** Recorded from Tor 0.4.9.18, the port message in the words of Linux. */
    @Test fun `why Tor ended`() {
        assertEquals(
            TorExitCause.PORT_IN_USE,
            cause(
                "Dec 22 23:00:57.674 [notice] Opening Socks listener on 127.0.0.1:54458",
                "Dec 22 23:00:57.675 [warn] Could not bind to 127.0.0.1:54458: Address already in use. Is Tor already running?",
                "Dec 22 23:00:57.675 [warn] Failed to parse/validate config: Failed to bind one of the listener ports.",
                "Dec 22 23:00:57.675 [err] Reading config failed--see warnings above.",
            ),
        )
        assertEquals(
            TorExitCause.CONFIG_REFUSED,
            cause(
                "Dec 22 23:00:57.795 [warn] Failed to parse/validate config: Bridge line did not parse. See logs for details.",
                "Dec 22 23:00:57.795 [err] Reading config failed--see warnings above.",
            ),
        )
        assertEquals(
            TorExitCause.WRONG_BINARY,
            cause("CANNOT LINK EXECUTABLE \"libTor.so\": library \"libssl.so\" not found"),
        )
        assertEquals(TorExitCause.OTHER, cause("Dec 22 23:00:57.795 [notice] Bootstrapped 5% (conn): Connecting to a relay"))
        assertEquals(TorExitCause.OTHER, cause())
    }

    @Test fun `the taken port is read from Tor's words for loopback and LAN listeners`() {
        assertEquals(
            54458,
            TorExitCause.portInUse(
                listOf("Dec 22 23:00:57.675 [warn] Could not bind to 127.0.0.1:54458: Address already in use."),
            ),
        )
        assertEquals(
            9050,
            TorExitCause.portInUse(
                listOf("Dec 22 23:00:57.675 [warn] Could not bind to 0.0.0.0:9050: Address already in use."),
            ),
        )
        assertEquals(null, TorExitCause.portInUse(listOf("Dec 22 23:00:57.795 [notice] Bootstrapped 5%")))
    }

    @Test fun `percent and stage`() {
        val expected = mapOf(
            0 to BootstrapStage.STARTING, 2 to BootstrapStage.STARTING_BRIDGE_PROGRAM, 5 to BootstrapStage.CONNECTING,
            10 to BootstrapStage.REACHED, 15 to BootstrapStage.HANDSHAKE, 40 to BootstrapStage.LOADING_NETWORK_LIST,
            74 to BootstrapStage.LOADING_RELAYS, 95 to BootstrapStage.BUILDING_CIRCUITS, 100 to BootstrapStage.DONE,
        )
        expected.forEach { (percent, stage) -> assertEquals(stage, BootstrapStage.of(percent)) }
    }

    @Test fun `new identities wait as long as in Tor`() {
        var now = 100_000L
        val limit = NewIdentityLimit { now }
        assertEquals(0, limit.request())
        now += 4_000
        assertEquals(6_000, limit.request())
        now += 1_000
        assertEquals("merged into the delayed one", 5_000, limit.request())
        now += 6_000
        assertEquals("ten seconds after the delayed one", 9_000, limit.request())
        now += 60_000
        assertEquals(0, limit.request())
    }
}
