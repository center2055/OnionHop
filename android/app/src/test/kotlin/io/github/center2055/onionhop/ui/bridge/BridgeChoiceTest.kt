package io.github.center2055.onionhop.ui.bridge

import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.settings.Settings
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class BridgeChoiceTest {
    @Test
    fun `every choice can be made and is then the current one`() {
        val settings = Settings(ownBridges = OBFS4)
        for (choice in BridgeChoice.entries) assertEquals(choice, settings.with(choice).bridgeChoice)
    }

    @Test
    fun `every transport has a choice`() {
        assertTrue(BridgeChoice.entries.mapNotNull { it.transport }.containsAll(Transport.entries))
    }

    /** People choose here without knowing what the names mean. */
    @Test
    fun `a way that shows Tor to the provider says so`() {
        val visible = BridgeChoice.entries.filter { it.transport?.isPluggable == false }
        assertEquals(listOf(BridgeChoice.DIRECT, BridgeChoice.VANILLA), visible)
        assertEquals(listOf(R.string.bridge_direct_hint, R.string.bridge_vanilla_hint), visible.map { it.hint })
    }

    @Test
    fun `own bridges do not count while there are none`() {
        assertEquals(BridgeChoice.SNOWFLAKE, Settings(transport = Transport.SNOWFLAKE, useOwnBridges = true).bridgeChoice)
    }

    @Test
    fun `turning own bridges off brings the former choice back`() {
        val settings = Settings(transport = Transport.MEEK, ownBridges = OBFS4).with(BridgeChoice.OWN)
        assertEquals(BridgeChoice.MEEK, settings.copy(useOwnBridges = false).bridgeChoice)
    }
}
