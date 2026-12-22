package io.github.center2055.onionhop.ui.home

import java.util.Locale
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class CountriesTest {
    private val german = allCountries(Locale.GERMAN)

    private fun find(query: String) = german.filter { it.matches(query) }.map { it.code }

    @Test
    fun `countries are in the order of the alphabet of the language`() {
        val names = german.map { it.name }
        // With the plain order of characters this one would come last.
        assertTrue(names.indexOf("Österreich") < names.indexOf("Polen"))
    }

    @Test
    fun `finds the name in the language, the English name and the code`() {
        assertEquals(listOf("at"), find(" osterr"))
        assertEquals(listOf("at"), find("AUSTRIA"))
        assertTrue("ir" in find("ir"))
        assertEquals(emptyList<String>(), find("nowhere"))
    }
}
