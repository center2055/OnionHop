package io.github.center2055.onionhop

import java.util.Locale
import org.junit.Assert.assertEquals
import org.junit.Test

class TextLanguageTest {
    @Test
    fun `without a translation, names and numbers are in the language of the texts`() {
        assertEquals("en", textLocale("en", Locale.forLanguageTag("fa-IR")).toLanguageTag())
    }

    @Test
    fun `the region of the phone stays if the language is the same`() {
        assertEquals("de-CH", textLocale("de", Locale.forLanguageTag("de-CH")).toLanguageTag())
    }
}
