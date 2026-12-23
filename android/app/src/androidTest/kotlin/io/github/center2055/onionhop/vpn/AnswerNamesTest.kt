package io.github.center2055.onionhop.vpn

import android.os.ParcelFileDescriptor
import android.system.Os
import android.system.OsConstants.AF_UNIX
import android.system.OsConstants.POLLIN
import android.system.OsConstants.SOCK_DGRAM
import android.system.StructPollfd
import androidx.test.platform.app.InstrumentationRegistry
import io.github.center2055.onionhop.hev.TProxyService
import java.io.File
import java.io.FileDescriptor
import java.net.InetAddress
import java.nio.ByteBuffer
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

/** Asks the tunnel library for a name. A pair of sockets stands for the VPN interface, so this needs no permission. */
class AnswerNamesTest {
    private class Answer(val error: Int, val addresses: Int, val lastAddress: ByteArray)

    private val config = File(InstrumentationRegistry.getInstrumentation().targetContext.cacheDir, "answer-names.yml")

    @After
    fun answerAgain() {
        TProxyService.TProxyAnswerNames(true)
        config.delete()
    }

    @Test
    fun namesAreAnsweredOnlyWhileTheyAreOn() {
        TProxyService.TProxyAnswerNames(false)
        withTunnel(epoch = 241) { ask ->
            assertIsTurnedAway(ask())
            TProxyService.TProxyAnswerNames(true)
            assertHasAddress(241, ask())
            TProxyService.TProxyAnswerNames(false)
            assertIsTurnedAway(ask())
        }
        // The next engine must not forget it.
        withTunnel(epoch = 242) { ask ->
            assertIsTurnedAway(ask())
            TProxyService.TProxyAnswerNames(true)
            assertHasAddress(242, ask())
        }
    }

    private fun assertIsTurnedAway(answer: Answer) {
        assertEquals("SERVFAIL", 2, answer.error)
        assertEquals(0, answer.addresses)
    }

    private fun assertHasAddress(epoch: Int, answer: Answer) {
        assertEquals(0, answer.error)
        assertEquals(1, answer.addresses)
        assertEquals(epoch, answer.lastAddress.first().toInt() and 0xff)
    }

    private fun withTunnel(epoch: Int, block: (ask: () -> Answer) -> Unit) {
        val inside = FileDescriptor()
        val outside = FileDescriptor()
        Os.socketpair(AF_UNIX, SOCK_DGRAM, 0, inside, outside)
        val tunnelEnd = ParcelFileDescriptor.dup(inside).also { Os.close(inside) }
        val phoneEnd = ParcelFileDescriptor.dup(outside).also { Os.close(outside) }
        config.writeText(hevConfig(socksPort = 1, epoch))
        try {
            assertTrue(TProxyService.TProxyStartService(config.path, tunnelEnd.fd))
            Thread.sleep(300)
            assertTrue("the tunnel ended at once", TProxyService.TProxyIsRunning())
            block { ask(phoneEnd.fileDescriptor) }
        } finally {
            TProxyService.TProxyStopService()
            tunnelEnd.close()
            phoneEnd.close()
        }
    }

    private fun ask(phone: FileDescriptor): Answer {
        val question = packet(DNS_QUESTION)
        Os.write(phone, question, 0, question.size)
        val answers = StructPollfd().apply {
            fd = phone
            events = POLLIN.toShort()
        }
        assertEquals("no answer", 1, Os.poll(arrayOf(answers), ANSWER_LIMIT_MILLIS))
        val buffer = ByteArray(1_500)
        val length = Os.read(phone, buffer, 0, buffer.size)
        val dns = buffer.copyOfRange(HEADERS, length)
        return Answer(dns[3].toInt() and 0xf, addresses = dns[7].toInt(), dns.takeLast(4).toByteArray())
    }

    /** From an app to the DNS address of the tunnel. The tunnel does not look at checksums. */
    private fun packet(payload: ByteArray): ByteArray = ByteBuffer.allocate(HEADERS + payload.size).apply {
        put(0x45).put(0).putShort(capacity().toShort()).putInt(0)
        put(64).put(17).putShort(0) // time to live, UDP
        put(InetAddress.getByName(TunnelAddresses.INTERFACE).address)
        put(InetAddress.getByName(TunnelAddresses.DNS).address)
        putShort(40_000.toShort()).putShort(53).putShort((UDP_HEADER + payload.size).toShort()).putShort(0)
        put(payload)
    }.array()

    private companion object {
        const val UDP_HEADER = 8
        const val HEADERS = 20 + UDP_HEADER
        const val ANSWER_LIMIT_MILLIS = 5_000

        /** Asks for the A record of example.com. */
        val DNS_QUESTION = byteArrayOf(0x12, 0x34, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0) +
            byteArrayOf(7) + "example".toByteArray() + byteArrayOf(3) + "com".toByteArray() +
            byteArrayOf(0, 0, 1, 0, 1)
    }
}
