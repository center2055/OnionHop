package io.github.center2055.onionhop.ui.apps

import java.util.Locale
import kotlin.random.Random
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class AppListTest {
    private fun app(name: String, packageName: String = "com.example.${name.lowercase()}", isSystem: Boolean = false) =
        InstalledApp(name, packageName, isSystem)

    private val bank = app("Bank")
    private val cafe = app("Café")
    private val chat = app("Chat")
    private val updater = app("Updater", isSystem = true)
    private val torBrowser = app("Tor Browser", "org.torproject.torbrowser")
    private val apps = listOf(bank, cafe, chat, torBrowser, updater)

    private fun sections(query: String = "", vararg first: InstalledApp) =
        appSections(apps, query, first.map { it.packageName }.toSet())

    @Test
    fun `system apps and apps with their own Tor stand apart`() =
        assertEquals(AppSections(listOf(bank, cafe, chat), listOf(updater), listOf(torBrowser)), sections())

    @Test
    fun `chosen apps come first, also those of the system`() {
        val sections = sections("", chat, updater)
        assertEquals(listOf(chat, updater, bank, cafe), sections.main)
        assertEquals(emptyList<InstalledApp>(), sections.system)
    }

    @Test
    fun `an app with its own Tor cannot get among the others`() =
        assertEquals(listOf(torBrowser), sections("", torBrowser).withOwnTor)

    @Test
    fun `the search ignores case, accents and space around the word`() {
        assertEquals(listOf(cafe), sections(" CAFE ").main)
        assertEquals(listOf(cafe), sections("café").main)
    }

    @Test
    fun `the search finds the package name too, and apps in every group`() {
        assertEquals(listOf(chat), sections("example.chat").main)
        assertEquals(listOf(torBrowser), sections("torproject").withOwnTor)
        assertEquals(listOf(updater), sections("upd").system)
        assertTrue(sections("nothing like this").isEmpty)
    }

    @Test
    fun `names are sorted the way people read them`() {
        val names = listOf("Zoo", "apple", "Äpfel", "Bank").map { app(it) }.sortedByName(Locale.GERMAN).map { it.name }
        assertEquals(listOf("Äpfel", "apple", "Bank", "Zoo"), names)
    }

    @Test
    fun `apps with the same name keep one order`() {
        val twins = listOf(app("Mail", "b.mail"), app("Mail", "a.mail"))
        assertEquals(listOf("a.mail", "b.mail"), twins.sortedByName(Locale.ROOT).map { it.packageName })
    }

    @Test
    fun `500 apps are sorted and split without losing or repeating one`() {
        val many = List(500) {
            app("App ${it.toString().padStart(3, '0')}", "com.example.app$it", isSystem = it % 3 == 0)
        }
        val sorted = many.shuffled(Random(1)).sortedByName(Locale.ROOT)
        assertEquals(many, sorted)

        val chosen = List(20) { "com.example.app${it * 7}" }.toSet()
        val sections = appSections(sorted, "", chosen)
        assertEquals(chosen, sections.main.take(20).map { it.packageName }.toSet())
        assertEquals(many.toSet(), (sections.main + sections.system).toSet())
        assertEquals(500, sections.main.size + sections.system.size)

        val found = appSections(sorted, "app 04", emptySet())
        assertEquals((40..49).map { "App 0$it" }, (found.main + found.system).map { it.name }.sorted())
    }
}
