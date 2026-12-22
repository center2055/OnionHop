package io.github.center2055.onionhop.ui

import org.junit.Assert.assertEquals
import org.junit.Test

class TextsTest {
    private fun assertFinds(typed: String, name: String) = assertEquals(name.forSearch(), typed.forSearch())

    @Test
    fun `the search ignores case, accents and space around the word`() = assertFinds(" CAFE ", "Café")

    @Test
    fun `the search knows both letters i of Turkish`() {
        assertFinds("ırak", "Irak")
        assertFinds("irlanda", "İrlanda")
    }

    @Test
    fun `the search finds Persian names with an Arabic keyboard and without half-spaces`() {
        assertFinds("آمر\u064A\u0643ا", "آمر\u06CC\u06A9ا")
        assertFinds("سر\u06CCلان\u06A9ا", "سر\u06CC\u200Cلان\u06A9ا")
    }
}
