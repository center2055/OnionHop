package io.github.center2055.onionhop.ui.home

import androidx.compose.ui.unit.dp
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class HomeLayoutTest {
    @Test
    fun `the window decides about the columns`() {
        assertEquals(HomeLayout.COLUMN, homeLayout(360.dp, 700.dp))
        assertEquals(HomeLayout.COLUMN, homeLayout(600.dp, 900.dp))
        assertEquals(HomeLayout.LOW, homeLayout(760.dp, 280.dp))
        assertEquals(HomeLayout.WIDE, homeLayout(1042.dp, 590.dp))
        // Half of a phone's screen is low but not wide.
        assertEquals(HomeLayout.COLUMN, homeLayout(360.dp, 300.dp))
    }

    @Test
    fun `the bulb leaves room for the text`() {
        for (layout in HomeLayout.entries) {
            for (height in listOf(250.dp, 590.dp, 900.dp)) {
                assertTrue(bulbHeight(layout, height, 1f) in 140.dp..320.dp)
                assertTrue(bulbHeight(layout, height, 2f) <= 160.dp)
            }
        }
        assertEquals(140.dp, bulbHeight(HomeLayout.COLUMN, 300.dp, 1f))
    }
}
