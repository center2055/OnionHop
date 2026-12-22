package io.github.center2055.onionhop.core.tor

import java.io.DataInputStream
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream

/** The client side of SOCKS5 as pluggable transports use it (RFC 1928 and 1929). */
object PtSocks {
    private const val VERSION = 5
    private const val AUTH_VERSION = 1
    private const val USERNAME_PASSWORD = 2
    private const val CONNECT = 1
    private const val IPV4 = 1
    private const val OK = 0
    private const val REPLY_ADDRESS_BYTES = 6

    /** Documentation address. A transport with a target of its own, such as meek, ignores where we ask it to go. */
    private val UNUSED_TARGET = byteArrayOf(192.toByte(), 0, 2, 1, 0, 80)

    /** Asks for a connection. Afterwards the streams carry the bytes of the transport. */
    fun connect(input: InputStream, output: OutputStream, credentials: PtCredentials) {
        val answers = DataInputStream(input)
        output.send(VERSION, 1, USERNAME_PASSWORD)
        answers.expect(VERSION, USERNAME_PASSWORD)
        output.send(
            AUTH_VERSION, credentials.username.size, *credentials.username.toInts(),
            credentials.password.size, *credentials.password.toInts(),
        )
        answers.expect(AUTH_VERSION, OK)
        output.send(VERSION, CONNECT, 0, IPV4, *UNUSED_TARGET.toInts())
        answers.expect(VERSION, OK, 0, IPV4)
        answers.readFully(ByteArray(REPLY_ADDRESS_BYTES))
    }

    private fun ByteArray.toInts() = IntArray(size) { this[it].toInt() }

    private fun OutputStream.send(vararg bytes: Int) {
        write(ByteArray(bytes.size) { bytes[it].toByte() })
        flush()
    }

    private fun DataInputStream.expect(vararg bytes: Int) = bytes.forEach { expected ->
        val got = readUnsignedByte()
        if (got != expected) throw IOException("The transport answered $got instead of $expected")
    }
}
