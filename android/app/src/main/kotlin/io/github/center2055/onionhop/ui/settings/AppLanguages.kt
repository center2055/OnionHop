package io.github.center2055.onionhop.ui.settings

import androidx.appcompat.app.AppCompatDelegate
import androidx.core.os.LocaleListCompat
import java.util.Locale

private const val SIMPLIFIED_CHINESE = "zh-CN"

/**
 * The languages the app is translated into, as language tags, in the order of the list: by their own names, first those
 * in Latin letters. A test compares this with the folders in `res`.
 */
internal val APP_LANGUAGES = listOf("de", "en", "es", "fr", "tr", "ru", "ar", "fa", SIMPLIFIED_CHINESE)

/** The language the user chose for this app, or null if it follows the phone. Android keeps it, not our settings. */
internal var chosenLanguage: String?
    get() = AppCompatDelegate.getApplicationLocales()[0]?.let { chosen ->
        APP_LANGUAGES.find { Locale.forLanguageTag(it).language == chosen.language }
    }
    set(tag) = AppCompatDelegate.setApplicationLocales(LocaleListCompat.forLanguageTags(tag))

/** In the language itself, because whoever looks for it may not read the current one. */
internal fun languageName(tag: String): String {
    if (tag == SIMPLIFIED_CHINESE) return "简体中文" // Java names the country instead of the script
    val language = Locale.forLanguageTag(tag)
    return language.getDisplayName(language).replaceFirstChar { it.titlecase(language) }
}
