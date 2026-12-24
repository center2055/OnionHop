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

    private fun ColumnFit.used(rest: Dp) = button.top + button.size + gap + rest

    @Test
    fun `in one column everything fits, and the button takes what is left`() {
        for (height in listOf(552.dp, 640.dp, 700.dp, 1000.dp)) {
            for (rest in listOf(190.dp, 260.dp, 350.dp)) {
                val fit = fit(height, rest)
                assertTrue("$height $rest $fit", fit.used(rest) <= height + 0.01.dp)
                assertTrue("$height $rest $fit", fit.button.size in 140.dp..ButtonMax)
            }
        }
        assertEquals(ButtonMax, fit(1000.dp, rest = 190.dp).button.size)
        // Too much text: scrolling is better than a button that has no room for its word.
        assertEquals(140.dp, fit(552.dp, rest = 700.dp).button.size)
        // A long word in a large font makes the circle wider, but not than the window.
        assertEquals(288.dp, fit(560.dp, rest = 400.dp, width = 320.dp, smallest = 288.dp).button.size)
    }

    @Test
    fun `the circle never touches the name`() {
        val names = listOf(name, DpSize(230.dp, 72.dp)) // the second one in a large font
        for (name in names) for (width in listOf(320.dp, 360.dp, 412.dp)) for (rest in listOf(190.dp, 350.dp, 700.dp)) {
            val fit = fit(552.dp, rest, width, name)
            val radius = fit.button.size.value / 2
            // From the centre of the circle to the lower end of the name, without its margins.
            val x = (width.value / 2 - (name.width.value - 24)).coerceAtLeast(0f)
            val y = fit.button.top.value + radius - (name.height.value - 12)
            assertTrue("$name $width $rest $fit", y > 0 && hypot(x, y) >= radius + 7.9f)
        }
    }

    @Test
    fun `free space is shared, and the rows do not drift away from the state`() {
        val lowest = fit(700.dp, rest = 700.dp - 232.dp - 12.dp).button.top
        val some = fit(700.dp, rest = 360.dp)
        assertTrue("$some", some.button.top > lowest && some.gap > 0.dp)
        assertEquals("nothing is left at the bottom", 700f, some.used(360.dp).value, 0.01f)

        val tall = fit(1200.dp, rest = 360.dp)
        assertEquals(96f, tall.gap.value, 0.01f)
        assertTrue("$tall", tall.used(360.dp) < 1200.dp)
    }

    @Test
    fun `a state gets the usual place of the button if it fits there`() {
        val usual = fit(700.dp, rest = 380.dp).button
        for (rest in listOf(190.dp, 300.dp, 380.dp)) {
            assertEquals("$rest", usual, usual.keptFor(700.dp - rest, fit(700.dp, rest).button))
        }

        val taller = usual.keptFor(700.dp - 440.dp, fit(700.dp, rest = 440.dp).button)
        assertTrue("it gives way: $taller", taller.top < usual.top)
        assertEquals("only as far as it has to", 260f, (taller.top + taller.size).value, 0.01f)

        val forLongWord = ButtonPlace(top = 40.dp, size = 256.dp)
        assertEquals("a shorter word", forLongWord, forLongWord.keptFor(300.dp, ButtonPlace(52.dp, 232.dp)))
    }

    @Test
    fun `within one state the button stays where it is as long as it can`() {
        val roomy = fit(700.dp, rest = 300.dp).button
        assertEquals("nothing changes", roomy, roomy.keptFor(400.dp, roomy))
        assertEquals("a note takes free space only", roomy, roomy.keptFor(370.dp, fit(700.dp, rest = 330.dp).button))

        val tight = roomy.keptFor(250.dp, fit(700.dp, rest = 450.dp).button)
        assertTrue("$tight", tight.size < roomy.size && tight.top + tight.size <= 250.01.dp)
        assertEquals("it does not grow again", tight, tight.keptFor(400.dp, roomy))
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
