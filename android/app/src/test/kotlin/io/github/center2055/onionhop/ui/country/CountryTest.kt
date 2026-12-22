package io.github.center2055.onionhop.ui.country

import java.util.Locale
import org.junit.Assert.assertEquals
import org.junit.Test

class CountryTest {
    private val german = countries(listOf("AT", "de", "se", "ci", "tr"), Locale.GERMAN)

    @Test
    fun `sorts by the names in the language of the app`() {
        assertEquals(listOf("Deutschland", "Österreich"), german.map { it.name }.filter { it in setOf("Deutschland", "Österreich") })
        assertEquals(listOf("ci", "de", "at", "se", "tr"), german.map { it.code })
    }

    @Test
    fun `finds names without accents, in English and by code`() {
        assertEquals(listOf("at"), german.search(" osterr").map { it.code })
        assertEquals(listOf("at"), german.search("AUSTRIA").map { it.code })
        assertEquals(listOf("se"), german.search("SE").map { it.code })
        assertEquals(listOf("ci"), german.search("cote").map { it.code })
        assertEquals(emptyList<Country>(), german.search("atlantis"))
    }

    @Test
    fun `shows all countries without a search`() {
        assertEquals(german, german.search("  "))
    }
}
