package io.github.center2055.onionhop.ui.home

import io.github.center2055.onionhop.countryName
import java.text.Collator
import java.text.Normalizer
import java.util.Locale

/** [code] is in lower case. */
internal data class Country(val code: String, val name: String) {
    private val searchable = listOf(name, countryName(code, Locale.ENGLISH), code).map(::plain)

    /** Also finds English names and ignores accents, so "turkiye" and "turkey" both find Türkiye. */
    fun matches(query: String): Boolean = plain(query).let { wanted -> searchable.any { wanted in it } }
}

/** In the order of the alphabet of [locale]. */
internal fun allCountries(locale: Locale): List<Country> = Locale.getISOCountries()
    .map { Country(it.lowercase(Locale.ROOT), countryName(it, locale)) }
    .sortedWith(compareBy(Collator.getInstance(locale)) { it.name })

private val accents = Regex("\\p{Mn}+")

private fun plain(text: String): String =
    Normalizer.normalize(text.trim(), Normalizer.Form.NFD).replace(accents, "").lowercase(Locale.ROOT)
