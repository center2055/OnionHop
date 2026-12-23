package io.github.center2055.onionhop.ui

import java.text.Normalizer
import java.util.Locale

/** Keeps an address in one piece inside a language that reads from right to left. */
internal fun leftToRight(address: String) = "\u2066$address\u2069"

/**
 * Both the searched text and what the user typed go through this. Then "cafe" finds "Café", the Turkish "ışık" finds
 * "Işık", and Persian names are found with an Arabic keyboard and without half-spaces.
 */
internal fun String.forSearch(): String =
    Normalizer.normalize(trim().lowercase(Locale.ROOT), Normalizer.Form.NFD)
        .replace(IGNORED, "")
        .replace('ı', 'i')
        .replace(ARABIC_YEH, '\u06CC')
        .replace(ARABIC_KAF, '\u06A9')

/** Accents and the half-space. */
private val IGNORED = Regex("[\\p{Mn}\\u200C]+")

// They look like their Persian twins, but are other characters.
private const val ARABIC_YEH = '\u064A'
private const val ARABIC_KAF = '\u0643'
