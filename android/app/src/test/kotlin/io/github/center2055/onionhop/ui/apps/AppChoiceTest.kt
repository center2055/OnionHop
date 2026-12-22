package io.github.center2055.onionhop.ui.apps

import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.vpn.AppRule
import org.junit.Assert.assertEquals
import org.junit.Test

class AppChoiceTest {
    @Test
    fun `apps are added to the current rule and taken away again`() {
        val one = AppRule.Only(emptySet()).withApp("a", true)
        assertEquals(AppRule.Only(setOf("a")), one)
        assertEquals(AppRule.Only(emptySet()), one.withApp("a", false))
        assertEquals(AppRule.Except(setOf("a", "b")), AppRule.Except(setOf("a")).withApp("b", true))
        assertEquals(AppRule.All, AppRule.All.withApp("a", true))
    }

    @Test
    fun `apps that go through Tor never become the ones that do not`() {
        val only = Settings(apps = AppRule.Only(setOf("a")))
        assertEquals(AppRule.Except(emptySet()), only.withAppMode(AppMode.EXCEPT).apps)
    }

    @Test
    fun `every mode gets its apps back`() {
        val settings = Settings(apps = AppRule.Only(setOf("a")))
            .withAppMode(AppMode.EXCEPT)
            .let { it.copy(apps = it.apps.withApp("b", true)) }
            .withAppMode(AppMode.ALL)

        assertEquals(AppRule.All, settings.apps)
        assertEquals(AppRule.Only(setOf("a")), settings.withAppMode(AppMode.ONLY).apps)
        assertEquals(AppRule.Except(setOf("b")), settings.withAppMode(AppMode.EXCEPT).apps)
    }

    @Test
    fun `the selected mode stays as it is when pressed again`() {
        val settings = Settings(apps = AppRule.Only(setOf("a")))
        assertEquals(settings, settings.withAppMode(AppMode.ONLY))
    }
}
