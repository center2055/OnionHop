package io.github.center2055.onionhop.core.tor

import org.junit.Assert.assertEquals
import org.junit.Assert.assertThrows
import org.junit.Test

class ControlTextTest {
    @Test fun `quotes what would end the string`() {
        assertEquals("\"{se}\"", ControlText.quote("{se}"))
        assertEquals("""a "b\"c\\d"""".substring(2), ControlText.quote("b\"c\\d"))
    }

    @Test fun `a command cannot carry a second one`() {
        assertThrows(IllegalArgumentException::class.java) { ControlText.quote("a\r\nSIGNAL HALT") }
    }

    @Test fun `words with and without a name`() {
        val words = ControlText.words("""7 BUILT A=1 B="two words" C="a \"b\" \\ \101\n" D= E""")
        assertEquals(listOf("7", "BUILT", "E"), words.plain)
        assertEquals(mapOf("A" to "1", "B" to "two words", "C" to "a \"b\" \\ A\n", "D" to ""), words.named)
    }
}
