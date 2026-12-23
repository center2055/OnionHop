package io.github.center2055.onionhop.core.tor

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test

/** The samples were recorded from Tor 0.4.9.18, except where a test says otherwise. */
class ControlMessageParserTest {
    private fun parse(text: String): List<ControlMessage> {
        val parser = ControlMessageParser()
        return text.trimIndent().lines().mapNotNull(parser::feed)
    }

    @Test fun `answers and events in between`() {
        val messages = parse(
            """
            250 OK
            650 BW 0 0
            250-status/bootstrap-phase=NOTICE BOOTSTRAP PROGRESS=0 TAG=starting SUMMARY="Starting"
            250 OK
            650 BW 0 0
            """,
        )
        assertEquals(listOf(250, 650, 250, 650), messages.map { it.status })
        assertEquals(listOf(false, true, false, true), messages.map { it.isEvent })
        assertEquals("NOTICE BOOTSTRAP PROGRESS=0 TAG=starting SUMMARY=\"Starting\"", messages[2].value("status/bootstrap-phase"))
    }

    @Test fun `several values in one answer`() {
        val message = parse(
            """
            250-version=0.4.9.18 (git-5c3821948ec0b73c)
            250-status/circuit-established=0
            250 OK
            """,
        ).single()
        assertTrue(message.isOk)
        assertEquals("0.4.9.18 (git-5c3821948ec0b73c)", message.value("version"))
        assertEquals("0", message.value("status/circuit-established"))
        assertNull(message.value("circuit-status"))
    }

    @Test fun `an empty value and a value in the last line`() {
        assertEquals("", parse("250-circuit-status=\n250 OK").single().value("circuit-status"))
        assertEquals("{se}", parse("250 ExitNodes={se}").single().value("ExitNodes"))
    }

    @Test fun `a block of lines`() {
        val message = parse(
            """
            250+config-text=
            ControlPort auto
            DisableNetwork 1
            .
            250 OK
            """,
        ).single()
        assertEquals("ControlPort auto\nDisableNetwork 1", message.value("config-text"))
    }

    /** Made up from control-spec 2.3: a leading dot is doubled, and a block may contain anything. */
    @Test fun `dots and status lines inside a block`() {
        val message = parse("250+key=\n..\n250 OK\n..a\n\n.\n250 OK").single()
        assertEquals(".\n250 OK\n.a\n", message.value("key"))
    }

    @Test fun `errors`() {
        val messages = parse(
            """
            515 Authentication failed: Wrong length on authentication cookie.
            552 Unrecognized key "nonsense"
            513 Unacceptable option value: Invalid router list.
            """,
        )
        assertEquals(listOf(515, 552, 513), messages.map { it.status })
        assertFalse(messages.any { it.isOk })
        assertEquals("Unrecognized key \"nonsense\"", messages[1].parts.single().text)
    }

    @Test fun `anything else is not a control port`() {
        listOf("", "HTTP/1.1 200 OK", "250", "25", "250_OK").forEach {
            assertThrows(ControlProtocolException::class.java) { ControlMessageParser().feed(it) }
        }
    }
}
