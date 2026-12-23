package io.github.center2055.onionhop.ui.home

import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import io.github.center2055.onionhop.R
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
    fun `beside other columns the bulb leaves room for the text`() {
        for (isLow in listOf(true, false)) {
            for (height in listOf(250.dp, 590.dp, 900.dp)) {
                assertTrue(bulbHeight(isLow, height, 1f) in 140.dp..320.dp)
                assertTrue(bulbHeight(isLow, height, 2f) <= 160.dp)
            }
        }
    }

    @Test
    fun `in one column everything fits, and the bulb takes what is left`() {
        fun ColumnFit.used(rest: Dp) = top + bulb + gap + rest
        for (height in listOf(552.dp, 640.dp, 700.dp, 1000.dp)) {
            for (rest in listOf(260.dp, 330.dp, 420.dp)) {
                val fit = fitColumn(height, name = 52.dp, rest, fontScale = 1f)
                assertTrue("$height $rest $fit", fit.used(rest) <= height)
                assertTrue("$height $rest $fit", fit.bulb in 96.dp..300.dp)
            }
        }
        // Too much text: scrolling is better than no bulb.
        assertEquals(96.dp, fitColumn(552.dp, name = 52.dp, rest = 700.dp, fontScale = 1f).bulb)
    }

    @Test
    fun `the bulb starts beside the name only where that saves a scroll and the name is small`() {
        assertEquals(12.dp, fitColumn(552.dp, name = 52.dp, rest = 420.dp, fontScale = 1f).top)
        assertEquals(52.dp, fitColumn(700.dp, name = 52.dp, rest = 420.dp, fontScale = 1f).top)
        assertEquals(80.dp, fitColumn(552.dp, name = 80.dp, rest = 420.dp, fontScale = 1.5f).top)
    }

    @Test
    fun `the bridge and the exit share a line`() {
        val bridge = HomeRow.Bridge(HomeText.Words(R.string.bridge_automatic))
        val exit = HomeRow.ExitChoice(null)
        val check = HomeRow.BrowserCheck(allApps = true)
        val rows = listOf(HomeRow.Route, bridge, exit, check)
        assertEquals(listOf(listOf(HomeRow.Route), listOf(bridge, exit), listOf(check)), homeLines(rows, canShare = true))
        assertEquals(rows.map(::listOf), homeLines(rows, canShare = false))
    }
}
