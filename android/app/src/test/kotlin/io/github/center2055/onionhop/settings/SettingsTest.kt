package io.github.center2055.onionhop.settings

import io.github.center2055.onionhop.connect.ConnectChoices
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.vpn.AppRule
import io.github.center2055.onionhop.vpn.VpnOptions
import org.junit.Assert.assertEquals
import org.junit.Test

class SettingsTest {
    private val fingerprint = "0123456789ABCDEF0123456789ABCDEF01234567"
    private val bridges = """
        obfs4 192.0.2.10:443 $fingerprint cert=${"A".repeat(70)} iat-mode=0
        obfs4 192.0.2.11:443 without its key
    """.trimIndent()

    @Test
    fun `a new user gets Smart Connect for all apps`() {
        assertEquals(ConnectChoices(), Settings().connectChoices())
        assertEquals(VpnOptions(), Settings().vpnOptions { true })
    }

    @Test
    fun `only valid own bridges are used, and only when they are chosen`() {
        val settings = Settings(country = "ir", transport = Transport.MEEK, ownBridges = bridges)
        assertEquals(ConnectChoices(Transport.MEEK), settings.connectChoices())

        val own = settings.copy(useOwnBridges = true).connectChoices().ownBridges
        assertEquals(listOf("192.0.2.10"), own.map { it.host })
    }

    @Test
    fun `only the chosen bridges are used, and all of them if they are gone`() {
        val both = bridges.lines().first() + "\n" + bridges.lines().first().replace("192.0.2.10", "192.0.2.12")
        val settings = Settings(useOwnBridges = true, ownBridges = both)
        fun hosts(vararg chosen: String) = settings.copy(chosenBridges = chosen.toSet()).connectChoices().ownBridges.map { it.host }

        assertEquals(listOf("192.0.2.10", "192.0.2.12"), hosts())
        assertEquals(listOf("192.0.2.12"), hosts(both.lines().last()))
        assertEquals(listOf("192.0.2.10", "192.0.2.12"), hosts("obfs4 192.0.2.99:443"))
        assertEquals("in the order of the list", hosts(), hosts(both.lines().last(), both.lines().first()))
        val turnedOff = settings.copy(useOwnBridges = false, chosenBridges = setOf(both.lines().last()))
        assertEquals(ConnectChoices(), turnedOff.connectChoices())
    }

    @Test
    fun `all apps go through Tor until the first one is chosen`() {
        assertEquals(AppRule.All, Settings(apps = AppRule.Only(emptySet())).vpnOptions { true }.apps)
        val chosen = AppRule.Only(setOf("com.example.chat"))
        assertEquals(chosen, Settings(apps = chosen).vpnOptions { true }.apps)
    }

    @Test
    fun `apps that are gone do not count`() {
        val names = setOf("com.example.chat", "com.example.gone")
        fun used(rule: AppRule) = Settings(apps = rule).vpnOptions { it != "com.example.gone" }.apps

        assertEquals(AppRule.Only(setOf("com.example.chat")), used(AppRule.Only(names)))
        assertEquals(AppRule.Except(setOf("com.example.chat")), used(AppRule.Except(names)))
        assertEquals(AppRule.All, used(AppRule.Only(setOf("com.example.gone"))))
        assertEquals(AppRule.All, used(AppRule.Except(setOf("com.example.gone"))))
    }
}
