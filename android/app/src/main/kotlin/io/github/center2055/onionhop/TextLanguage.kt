package io.github.center2055.onionhop

import android.content.Context
import androidx.compose.runtime.Composable
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.res.stringResource
import java.util.Locale

/**
 * The language to write numbers and names in: the one the texts are in, which is not the phone's if there is no
 * translation for that. Otherwise Persian digits end up in English sentences.
 */
@Composable
fun textLocale(): Locale = textLocale(stringResource(R.string.text_language), LocalConfiguration.current.locales[0])

fun Context.textLocale(): Locale =
    textLocale(getString(R.string.text_language), resources.configuration.locales[0])

/** Keeps the region of the [phone] if the language is the same, because it decides how numbers look. */
internal fun textLocale(textLanguage: String, phone: Locale): Locale {
    val language = Locale.forLanguageTag(textLanguage)
    return if (language.language == phone.language) phone else language
}
