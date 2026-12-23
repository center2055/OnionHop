package io.github.center2055.onionhop.core.tor

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class TorVersionTest {
    @Test fun `finds the number`() {
        assertEquals("0.4.9.18", torVersionNumber("Tor version 0.4.9.18."))
        assertEquals("0.4.9.18", torVersionNumber("Tor version 0.4.9.18 (git-1a2b3c4d5e6f7a8b)."))
        assertEquals("0.5.0.1-alpha-dev", torVersionNumber("Tor version 0.5.0.1-alpha-dev (git-1a2b3c)."))
    }

    @Test fun `is silent about anything else`() {
        for (line in listOf("", "Tor version", "Tor version unknown", "This is Tor version 0.4.9.18", "tor: not found")) {
            assertNull(line, torVersionNumber(line))
        }
    }
}
