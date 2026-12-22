package io.github.center2055.onionhop.ui.settings

import java.io.File
import org.junit.Assert.assertEquals
import org.junit.Test

class AppLanguagesTest {
    /** English is in `values`, the others are in folders such as `values-de`, `values-zh-rCN` and `values-b+zh+Hans`. */
    @Test
    fun `offers exactly the languages that have texts`() {
        val translated = File("src/main/res").listFiles().orEmpty()
            .filter { it.name.startsWith("values-") && File(it, "strings.xml").exists() }
            .map { it.name.removePrefix("values-").removePrefix("b+").replace('+', '-').replace("-r", "-") }
        assertEquals((translated + "en").toSet(), APP_LANGUAGES.toSet())
    }

    @Test
    fun `names each language in itself`() {
        assertEquals(
            listOf("Deutsch", "English", "Español", "Français", "Türkçe", "Русский", "العربية", "فارسی", "简体中文"),
            APP_LANGUAGES.map(::languageName),
        )
    }
}
