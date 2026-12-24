package io.github.center2055.onionhop.ui.home

import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.DpSize
import androidx.compose.ui.unit.dp
import io.github.center2055.onionhop.R
import kotlin.math.hypot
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
    fun `beside other columns the button leaves room for the text`() {
        for (height in listOf(250.dp, 590.dp, 900.dp)) {
            assertTrue(buttonSize(isLow = true, height, 1f) in 140.dp..minOf(height, ButtonMax))
            assertTrue(buttonSize(isLow = false, height, 1f) in 140.dp..ButtonMax)
            assertTrue(buttonSize(isLow = false, height, 2f) <= 220.dp)
        }
    }

    private val name = DpSize(144.dp, 52.dp)

    private fun fit(height: Dp, rest: Dp, width: Dp = 360.dp, name: DpSize = this.name, smallest: Dp = 140.dp) =
        fitColumn(DpSize(width, height), name, rest, smallest)

    private fun ColumnFit.used(rest: Dp) = top + button + gap + rest

    @Test
    fun `in one column everything fits, and the button takes what is left`() {
        for (height in listOf(552.dp, 640.dp, 700.dp, 1000.dp)) {
            for (rest in listOf(190.dp, 260.dp, 350.dp)) {
                val fit = fit(height, rest)
                assertTrue("$height $rest $fit", fit.used(rest) <= height + 0.01.dp)
                assertTrue("$height $rest $fit", fit.button in 140.dp..ButtonMax)
            }
        }
        assertEquals(ButtonMax, fit(1000.dp, rest = 190.dp).button)
        // Too much text: scrolling is better than a button that has no room for its word.
        assertEquals(140.dp, fit(552.dp, rest = 700.dp).button)
        // A long word in a large font makes the circle wider, but not than the window.
        assertEquals(288.dp, fit(560.dp, rest = 400.dp, width = 320.dp, smallest = 288.dp).button)
    }

    @Test
    fun `the circle never touches the name`() {
        val names = listOf(name, DpSize(230.dp, 72.dp)) // the second one in a large font
        for (name in names) for (width in listOf(320.dp, 360.dp, 412.dp)) for (rest in listOf(190.dp, 350.dp, 700.dp)) {
            val fit = fit(552.dp, rest, width, name)
            val radius = fit.button.value / 2
            // From the centre of the circle to the lower end of the name, without its margins.
            val x = (width.value / 2 - (name.width.value - 24)).coerceAtLeast(0f)
            val y = fit.top.value + radius - (name.height.value - 12)
            assertTrue("$name $width $rest $fit", y > 0 && hypot(x, y) >= radius + 7.9f)
        }
    }

    @Test
    fun `within one state the button stays where it is as long as it can`() {
        val roomy = fit(700.dp, rest = 300.dp)
        assertEquals("nothing changes", roomy, roomy.keptFor(400.dp, roomy))

        val note = roomy.keptFor(370.dp, fit(700.dp, rest = 330.dp))
        assertEquals("a note takes free space only", roomy.copy(gap = note.gap), note)

        val tight = roomy.keptFor(250.dp, fit(700.dp, rest = 450.dp))
        assertTrue("$tight", tight.button < roomy.button && tight.used(450.dp) <= 700.01.dp)

        val again = tight.keptFor(400.dp, roomy)
        assertEquals("it does not grow again", tight.button, again.button)
        assertEquals(tight.top, again.top)
    }

    @Test
    fun `the word and the onion have room in the circle`() {
        for (diameter in listOf(143.dp, 200.dp, 300.dp)) for (share in listOf(0.2f, 0.6f, 0.86f)) {
            val word = DpSize(diameter * share, 24.dp)
            val fit = fitCircle(diameter, word)
            val radius = diameter.value / 2
            assertTrue("$diameter $share $fit", fit.onion >= 56.dp)
            assertTrue("$diameter $share $fit", fit.onionTop + fit.onion < fit.wordTop)
            val wordEnd = (fit.wordTop + word.height).value - radius
            assertTrue("$diameter $share $fit", hypot(word.width.value / 2, wordEnd) <= radius - 5.9f)
            // The tip of the arrow is the part of the onion that is closest to the edge.
            val tip = hypot(0.5f * fit.onion.value, (fit.onionTop + fit.onion * 0.22f).value - radius)
            assertTrue("$diameter $share $fit", tip <= radius - 5.9f)
        }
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
