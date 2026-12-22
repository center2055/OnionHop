package io.github.center2055.onionhop.ui.apps

import io.github.center2055.onionhop.vpn.APPS_WITH_OWN_TOR
import java.text.Collator
import java.text.Normalizer
import java.util.Locale

/** An app that may use the internet. [isSystem] is true for parts of Android that the user cannot open. */
data class InstalledApp(val name: String, val packageName: String, val isSystem: Boolean) {
    private val searchText = "$name\n$packageName".forSearch()

    /** [text] must come from [forSearch]. */
    internal fun contains(text: String) = text in searchText
}

/** The groups of the list. */
data class AppSections(
    val main: List<InstalledApp>,
    val system: List<InstalledApp>,
    /** Not for the user to choose, because these reach Tor without us. */
    val withOwnTor: List<InstalledApp>,
) {
    val isEmpty get() = main.isEmpty() && system.isEmpty() && withOwnTor.isEmpty()
}

/** Keeps the order of [apps], but puts those in [first] to the top. That way a chosen system app is never hidden. */
internal fun appSections(apps: List<InstalledApp>, query: String, first: Set<String>): AppSections {
    val text = query.forSearch()
    val (withOwnTor, choosable) = apps.filter { it.contains(text) }.partition { it.packageName in APPS_WITH_OWN_TOR }
    val (top, rest) = choosable.partition { it.packageName in first }
    val (system, user) = rest.partition { it.isSystem }
    return AppSections(top + user, system, withOwnTor)
}

/** The way people expect in their language, for example with "Ä" next to "A". */
internal fun List<InstalledApp>.sortedByName(locale: Locale = Locale.getDefault()): List<InstalledApp> {
    val collator = Collator.getInstance(locale)
    return sortedWith(
        Comparator<InstalledApp> { a, b -> collator.compare(a.name, b.name) }.thenBy { it.packageName },
    )
}

private val accents = Regex("\\p{Mn}+")

/** So that "cafe" finds "Café". */
private fun String.forSearch() =
    Normalizer.normalize(trim().lowercase(Locale.ROOT), Normalizer.Form.NFD).replace(accents, "")
