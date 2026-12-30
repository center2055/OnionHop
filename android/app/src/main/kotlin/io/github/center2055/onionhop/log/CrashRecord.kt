package io.github.center2055.onionhop.log

import java.io.File
import java.io.PrintWriter
import java.io.StringWriter
import java.time.Instant

/**
 * Keeps the stack trace of the last uncaught exception in a small file in no-backup storage.
 * The next start reads it once and moves it into the journal, where it can be copied for a report.
 */
internal object CrashRecord {
    private const val FILE_NAME = "last-crash.txt"
    private const val LIMIT_CHARS = 64 * 1024

    /** Writes the trace; failures here must never replace the original crash. */
    fun save(dir: File, thread: Thread, throwable: Throwable) {
        try {
            val trace = StringWriter().also { writer ->
                PrintWriter(writer).use { throwable.printStackTrace(it) }
            }
            val text = "Crash at ${Instant.now()} in ${thread.name}\n$trace".take(LIMIT_CHARS)
            File(dir, FILE_NAME).writeText(text)
        } catch (_: Throwable) {
            // Nothing useful can be done while the process is already dying.
        }
    }

    /** Returns the previous trace and removes the file, or null when there is none. */
    fun take(dir: File): String? {
        val file = File(dir, FILE_NAME)
        return try {
            if (!file.isFile) return null
            val text = file.readText()
            file.delete()
            text
        } catch (_: Throwable) {
            null
        }
    }
}
