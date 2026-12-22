package io.github.center2055.onionhop.net

import java.io.IOException
import java.net.ServerSocket
import java.net.Socket
import java.net.SocketException
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test

class SocksPortTest {
    private val port = SocksPort()

    @After
    fun release() = port.release()

    private fun listen() = ServerSocket(port.number.value, 1, LOOPBACK)

    @Test
    fun `no other app can take the port while it is guarded`() {
        port.guard()
        assertThrows(IOException::class.java) { listen() }
    }

    @Test
    fun `whoever connects to the guard is turned away at once`() {
        port.guard()
        repeat(3) {
            assertThrows(SocketException::class.java) {
                Socket(LOOPBACK, port.number.value).use {
                    it.soTimeout = 5_000
                    it.getInputStream().read()
                }
            }
        }
    }

    @Test
    fun `Tor gets the same port every time`() {
        port.guard()
        val number = port.number.value
        assertTrue(number > 0)
        repeat(3) {
            port.release()
            listen().close()
            port.guard()
            assertEquals(number, port.number.value)
        }
    }

    @Test
    fun `a port that another app has taken is given up`() {
        port.guard()
        val taken = port.number.value
        port.release()
        listen().use {
            port.guard()
            assertNotEquals(taken, port.number.value)
            assertThrows(IOException::class.java) { listen() }
        }
    }
}
