package io.github.center2055.onionhop.look

import java.io.File
import javax.xml.parsers.DocumentBuilderFactory
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import org.w3c.dom.Element

/** Compares [AppLook] with the manifest: a mistake there takes the app off people's home screens. */
class AppLookTest {
    private val manifest = DocumentBuilderFactory.newInstance().newDocumentBuilder()
        .parse(File("src/main/AndroidManifest.xml")).documentElement
    private val aliases = manifest.all("activity-alias").associateBy { NAMESPACE + it.getAttribute("android:name") }

    @Test
    fun `every look has its icon in the manifest, and only our own is on at first`() {
        assertEquals(AppLook.entries.map { it.alias }.toSet(), aliases.keys)
        assertEquals(
            listOf(AppLook.ONIONHOP.alias),
            aliases.filterValues { it.getAttribute("android:enabled") != "false" }.keys.toList(),
        )
        for ((name, alias) in aliases) {
            assertEquals(name, ".AppActivity", alias.getAttribute("android:targetActivity"))
            assertEquals(name, "true", alias.getAttribute("android:exported"))
            assertTrue(name, LAUNCHER in alias.all("category").map { it.getAttribute("android:name") })
        }
    }

    /** People who have these icons on their home screen would lose them. */
    @Test
    fun `no name ever changes`() = assertEquals(
        listOf("MainActivity", "look.Notes", "look.Calculator", "look.Weather").map { "$NAMESPACE.$it" },
        AppLook.entries.map { it.alias },
    )

    /** An icon of its own would stay in the launcher whatever the user chooses. */
    @Test
    fun `the activity itself has no icon`() {
        val activities = manifest.all("activity")
        assertEquals(listOf(".AppActivity"), activities.map { it.getAttribute("android:name") })
        assertEquals(emptyList<Element>(), activities.flatMap { it.all("category") })
    }

    private fun Element.all(tag: String): List<Element> =
        getElementsByTagName(tag).let { found -> List(found.length) { found.item(it) as Element } }

    private companion object {
        const val NAMESPACE = "io.github.center2055.onionhop"
        const val LAUNCHER = "android.intent.category.LAUNCHER"
    }
}
