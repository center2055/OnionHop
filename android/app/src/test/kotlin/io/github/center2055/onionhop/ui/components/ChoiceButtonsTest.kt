package io.github.center2055.onionhop.ui.components

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class ChoiceButtonsTest {
    private fun perLine(count: Int, room: Int) = buttonsPerLine(count) { it <= room }

    @Test
    fun `one line if there is room, else two equal ones, else rows`() {
        assertEquals(listOf(4, 2, 2, null), listOf(4, 3, 2, 1).map { perLine(count = 4, room = it) })
        assertEquals(3, perLine(count = 3, room = 3))
        assertNull("no line with a gap in it", perLine(count = 3, room = 2))
        assertNull("no lines with one button", perLine(count = 2, room = 1))
    }
}
