package io.github.center2055.onionhop.core.update

import java.io.File
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class LatestVersionTest {
    private fun named(name: String) = LatestVersion.parse("""{"versionCode": 3130190, "versionName": "$name"}""")

    @Test
    fun `reads a version and ignores what it does not know`() {
        val json = """{"versionCode": 3130190, "versionName": "3.13.1", "url": "https://example.com"}"""
        assertEquals(LatestVersion(3_13_01_90, "3.13.1"), LatestVersion.parse(json))
    }

    @Test
    fun `the name can only be a version`() {
        assertNotNull(named("3.13.1-beta.12"))
        assertNotNull(named("1".repeat(20)))
        val others = listOf("", "1".repeat(21), "3.13 1", "https://example.com", "3.13.1\\n", "\u0663.\u0661", "\u202E3")
        for (name in others) assertNull(name, named(name))
    }

    @Test
    fun `refuses everything else`() {
        val others = listOf(
            "", "404: Not Found", "<html>blocked</html>", "[]", "{}", """{"versionCode": 3130190}""",
            """{"versionCode": 0, "versionName": "3.13.1"}""",
            """{"versionCode": 99999999999, "versionName": "3.13.1"}""",
            """{"versionCode": "new", "versionName": "3.13.1"}""",
        )
        for (text in others) assertNull(text, LatestVersion.parse(text))
    }

    /** A mistake in this file would leave everybody without the notice, and nobody would see that. */
    @Test
    fun `the published file is readable`() {
        assertNotNull(LatestVersion.parse(File(System.getProperty("latestVersion")).readText()))
    }

    @Test
    fun `has two mirrors for the same file`() {
        assertEquals(2, LatestVersion.URLS.size)
        assertTrue(LatestVersion.URLS.all { it.startsWith("https://") && it.endsWith("/android/latest.json") })
    }
}
