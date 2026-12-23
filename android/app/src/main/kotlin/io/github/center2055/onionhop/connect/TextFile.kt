package io.github.center2055.onionhop.connect

import java.io.File
import java.io.FileOutputStream
import java.io.IOException
import java.nio.file.Files
import java.nio.file.StandardCopyOption
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/**
 * A small file that holds either the old or the new text, whenever the app is killed. Never fails, because neither a
 * damaged file nor a full disk may stop anybody from connecting.
 */
internal class TextFile(private val file: File, private val io: CoroutineDispatcher = Dispatchers.IO) {
    /** 0 if there is no file. */
    val savedAtMillis: Long get() = file.lastModified()

    /** Null if there is nothing usable. */
    suspend fun read(): String? = withContext(io) {
        try {
            if (file.length() in 1..MAX_BYTES) file.readText() else null
        } catch (_: IOException) {
            null
        }
    }

    suspend fun write(text: String): Unit = withContext(io) {
        val next = File("${file.path}.new")
        try {
            Files.createDirectories(file.toPath().parent)
            FileOutputStream(next).use { output ->
                output.write(text.encodeToByteArray())
                output.fd.sync()
            }
            Files.move(next.toPath(), file.toPath(), StandardCopyOption.ATOMIC_MOVE)
        } catch (_: IOException) {
            next.delete()
        }
    }

    private companion object {
        const val MAX_BYTES = 512 * 1024L
    }
}
