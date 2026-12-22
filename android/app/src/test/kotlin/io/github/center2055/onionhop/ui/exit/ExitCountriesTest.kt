package io.github.center2055.onionhop.ui.exit

import java.io.File
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class ExitCountriesTest {
    @Test
    fun `leaves out what nobody can choose`() {
        val json = """{"UpdatedUtc": "x", "Countries": [
            {"CountryCode": "al", "CountryName": "Albania", "ExitNodes": 0},
            {"CountryCode": "eu", "CountryName": "Europe", "ExitNodes": 2},
            {"CountryCode": "at", "CountryName": "Austria", "ExitNodes": 123}
        ]}"""
        assertEquals(mapOf("at" to 123), parseExitCountries(json))
    }

    @Test
    fun `the file in the app has countries that the settings accept`() {
        val exits = parseExitCountries(File("src/main/assets/exit-countries.json").readText())
        assertTrue(exits.size > 20)
        assertTrue(exits.keys.all { code -> code.length == 2 && code.all { it in 'a'..'z' } })
    }
}
