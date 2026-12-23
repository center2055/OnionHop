package io.github.center2055.onionhop.core.tor

import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.io.EOFException
import java.io.IOException
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertThrows
import org.junit.Test

class PluggableTransportTest {
    private fun bytes(vararg values: Int) = ByteArray(values.size) { values[it].toByte() }

    @Test fun `start messages`() {
        assertNull(PtMessage.parse("VERSION 1"))
        assertEquals(PtMessage.Listening("meek_lite", 40321), PtMessage.parse("CMETHOD meek_lite socks5 127.0.0.1:40321"))
        assertEquals(PtMessage.Ready, PtMessage.parse("CMETHODS DONE"))
        listOf("ENV-ERROR no TOR_PT_STATE_LOCATION", "CMETHOD-ERROR meek_lite no such method", "VERSION-ERROR no-version")
            .forEach { assertEquals(PtMessage.Failed(it), PtMessage.parse(it)) }
    }

    @Test fun `short arguments fit into the user name`() {
        val credentials = PtCredentials.of(mapOf("targets" to "https://a.example|b.example+c.example", "x" to "1;2=3\\4"))
        assertEquals("targets=https://a.example|b.example+c.example;x=1\\;2\\=3\\\\4", String(credentials.username))
        assertArrayEquals(byteArrayOf(0), credentials.password)
    }

    @Test fun `long arguments go on in the password`() {
        val credentials = PtCredentials.of(mapOf("k" to "v".repeat(300)))
        assertEquals(255, credentials.username.size)
        assertEquals(47, credentials.password.size)
        assertThrows(IllegalArgumentException::class.java) { PtCredentials.of(mapOf("k" to "v".repeat(509))) }
        assertThrows(IllegalArgumentException::class.java) { PtCredentials.of(emptyMap()) }
    }

    @Test fun `handshake`() {
        val sent = ByteArrayOutputStream()
        val answers = ByteArrayInputStream(bytes(5, 2, 1, 0, 5, 0, 0, 1, 0, 0, 0, 0, 0, 0, 77))
        PtSocks.connect(answers, sent, PtCredentials.of(mapOf("a" to "b")))
        assertArrayEquals(bytes(5, 1, 2, 1, 3, 'a'.code, '='.code, 'b'.code, 1, 0, 5, 1, 0, 1, 192, 0, 2, 1, 0, 80), sent.toByteArray())
        assertEquals("the first byte of the tunnel is still there", 77, answers.read())
    }

    @Test fun `refused or cut off`() {
        val credentials = PtCredentials.of(mapOf("a" to "b"))
        fun connect(vararg answers: Int) = PtSocks.connect(ByteArrayInputStream(bytes(*answers)), ByteArrayOutputStream(), credentials)
        assertThrows(IOException::class.java) { connect(5, 2, 1, 0, 5, 5, 0, 1, 0, 0, 0, 0, 0, 0) }
        assertThrows(EOFException::class.java) { connect(5, 2, 1) }
    }
}
