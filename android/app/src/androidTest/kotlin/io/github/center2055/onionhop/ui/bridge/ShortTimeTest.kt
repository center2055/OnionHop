package io.github.center2055.onionhop.ui.bridge

import androidx.test.ext.junit.runners.AndroidJUnit4
import java.time.LocalDateTime
import java.time.ZoneId
import java.util.Locale
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith

/** Android itself writes these, so they cannot be tested on a PC. */
@RunWith(AndroidJUnit4::class)
class ShortTimeTest {
    private val time = LocalDateTime.of(2026, 12, 20, 14, 5).atZone(ZoneId.systemDefault()).toInstant().toEpochMilli()

    @Test
    fun usesTheLanguageOfTheTexts() {
        assertEquals("12/20/26", shortDate(time, Locale.US))
        assertEquals("20.12.26", shortDate(time, Locale.GERMANY))
        assertEquals("14:05", shortTime(time, Locale.US, is24Hour = true))
        assertTrue(shortTime(time, Locale.US, is24Hour = false).startsWith("2:05"))
    }

    @Test
    fun usesPersianDigits() {
        val persian = Locale.forLanguageTag("fa")
        for (text in listOf(shortDate(time, persian), shortTime(time, persian, is24Hour = true))) {
            assertTrue(text, text.none { it in '0'..'9' })
        }
    }
}
