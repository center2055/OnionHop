package io.github.center2055.onionhop.engine

import android.net.LocalSocket
import android.net.LocalSocketAddress
import java.io.Closeable
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream

/** Two streams to Tor's control port. Closing it ends a read that is waiting. */
interface ControlConnection : Closeable {
    val input: InputStream
    val output: OutputStream
}

/** The control port as a unix socket, which no other app on the phone can reach. */
class LocalControlConnection(path: String) : ControlConnection {
    private val socket = LocalSocket()

    init {
        try {
            socket.connect(LocalSocketAddress(path, LocalSocketAddress.Namespace.FILESYSTEM))
        } catch (e: IOException) {
            socket.close()
            throw e
        }
    }

    override val input: InputStream = socket.inputStream
    override val output: OutputStream = socket.outputStream

    override fun close() {
        try {
            socket.shutdownInput() // close() alone does not wake up a thread that is reading
        } catch (_: IOException) {
            // Tor has closed its side already.
        }
        socket.close()
    }
}
