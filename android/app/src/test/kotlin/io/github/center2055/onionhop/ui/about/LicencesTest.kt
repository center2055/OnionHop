package io.github.center2055.onionhop.ui.about

import java.io.File
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class LicencesTest {
    @Test
    fun `every text is in the app`() {
        // The folder of Tor is not in the repository: scripts/fetch-tor.sh fills it.
        val files = Licence.entries.map { it.file }.filterNot { it.startsWith("tor/") }
        for (file in files) assertTrue(file, File("src/main/assets/licenses/$file").length() > 0)
    }

    @Test
    fun `splits a text at its blank lines and keeps the other line breaks`() {
        assertEquals(listOf("Title", "  one\n  two", "three"), paragraphs("Title\n\n  one\n  two\n \n\nthree\r\n\r\n"))
    }
}
