package io.github.center2055.onionhop.ui.country

import java.text.Collator
import java.text.Normalizer
import java.util.Locale

/** [code] is two lowercase letters, as in the settings. [name] is in the language of the app. */
data class Country(val code: String, val name: String, val englishName: String)

fun countryName(code: String, language: Locale): String =
    Locale.Builder().setRegion(code).build().getDisplayCountry(language)

/** In the order that people who read this [language] expect. */
internal fun countries(codes: Collection<String>, language: Locale): List<Country> {
    val order = Collator.getInstance(language)
    return codes
        .map { Country(it.lowercase(), countryName(it, language), countryName(it, Locale.ENGLISH)) }
        .sortedWith { one, other -> order.compare(one.name, other.name) }
}

/** Finds a country by a part of its name, also in English and without accents, or by its code. */
internal fun List<Country>.search(query: String): List<Country> {
    val wanted = query.trim().simplified()
    if (wanted.isEmpty()) return this
    return filter { wanted in it.name.simplified() || wanted in it.englishName.simplified() || wanted == it.code }
}

private val ACCENTS = Regex("\\p{M}+")

private fun String.simplified() = Normalizer.normalize(this, Normalizer.Form.NFD).replace(ACCENTS, "").lowercase(Locale.ROOT)
