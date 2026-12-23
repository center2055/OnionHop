package io.github.center2055.onionhop.ui

import androidx.compose.runtime.saveable.SaverScope
import io.github.center2055.onionhop.ui.Destination.ABOUT
import io.github.center2055.onionhop.ui.Destination.APPS
import io.github.center2055.onionhop.ui.Destination.BRIDGE
import io.github.center2055.onionhop.ui.Destination.HOME
import io.github.center2055.onionhop.ui.Destination.LICENCES
import io.github.center2055.onionhop.ui.Destination.OWN_BRIDGES
import io.github.center2055.onionhop.ui.Destination.SETTINGS
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class NavigatorTest {
    private val navigator = Navigator()

    @Test
    fun `every destination of the bar keeps its screens`() {
        navigator.open(BRIDGE)
        navigator.open(SETTINGS)
        navigator.open(ABOUT)
        navigator.open(LICENCES)
        navigator.open(HOME)
        assertEquals(HOME, navigator.top)
        assertEquals(listOf(HOME, BRIDGE), navigator.stackOf(HOME))
        assertEquals(listOf(SETTINGS, ABOUT, LICENCES), navigator.stackOf(SETTINGS))
    }

    @Test
    fun `back goes up, then to Home`() {
        navigator.open(SETTINGS)
        navigator.open(ABOUT)
        navigator.back()
        assertEquals(listOf(SETTINGS), navigator.stackOf(SETTINGS))
        assertEquals(SETTINGS, navigator.top)
        navigator.back()
        assertEquals(HOME, navigator.top)
    }

    @Test
    fun `opening a screen that is already open goes back to it`() {
        navigator.open(BRIDGE)
        navigator.open(OWN_BRIDGES)
        navigator.open(BRIDGE)
        assertEquals(listOf(HOME, BRIDGE), navigator.stackOf(HOME))
        navigator.open(HOME)
        assertEquals(listOf(HOME), navigator.stackOf(HOME))
    }

    @Test
    fun `survives the end of the process`() {
        navigator.open(APPS)
        navigator.open(HOME)
        navigator.open(BRIDGE)
        navigator.open(APPS)
        val saved = with(Navigator.Saver) { SaverScope { true }.save(navigator) }
        val restored = Navigator.Saver.restore(checkNotNull(saved))
        assertEquals(APPS, restored?.top)
        assertEquals(listOf(HOME, BRIDGE), restored?.stackOf(HOME))
        assertNull(Navigator.Saver.restore(arrayListOf(arrayListOf("MAP"))))
    }
}
