package io.github.center2055.onionhop.ui.home

import org.junit.Assert.assertEquals
import org.junit.Test

class ProxyCircuitsTest {
    @Test
    fun `all circuits without a name become one group and their bytes add up`() {
        val grouped = groupProxyCircuits(
            listOf(
                ProxyCircuit("1", null, 10),
                ProxyCircuit("2", "alice", 5),
                ProxyCircuit("3", null, 20),
                ProxyCircuit("4", "alice", 7),
                ProxyCircuit("5", "bob", 3),
            ),
        )
        assertEquals(
            listOf(
                ProxyCircuitGroup(null, 30),
                ProxyCircuitGroup("alice", 12),
                ProxyCircuitGroup("bob", 3),
            ),
            grouped,
        )
    }

    @Test
    fun `an empty circuit list stays empty`() {
        assertEquals(emptyList<ProxyCircuitGroup>(), groupProxyCircuits(emptyList()))
    }
}
