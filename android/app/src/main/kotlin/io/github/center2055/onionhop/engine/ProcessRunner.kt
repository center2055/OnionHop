package io.github.center2055.onionhop.engine

import android.content.Context
import android.system.ErrnoException
import android.system.Os
import android.system.OsConstants
import java.io.File
import java.io.IOException
import java.util.Collections
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/**
 * Starts the programs that came with the app. Android only lets an app execute files that the system unpacked at
 * install time, so they live in the library directory. Its path changes with every update and is never kept.
 */
class ProcessRunner(private val context: Context, private val io: CoroutineDispatcher = Dispatchers.IO) {
    data class Finished(val exitCode: Int, val output: List<String>)

    fun pathOf(program: String): String = File(context.applicationInfo.nativeLibraryDir, program).path

    /** [onLine] gets every line the program prints, on a thread of its own. Fails with [IOException]. */
    suspend fun start(
        program: String,
        arguments: List<String>,
        environment: Map<String, String> = emptyMap(),
        onLine: (String) -> Unit,
    ): RunningProcess {
        val builder = ProcessBuilder(listOf(pathOf(program)) + arguments)
            .directory(File(context.applicationInfo.nativeLibraryDir))
            .redirectErrorStream(true)
            .apply {
                environment()["HOME"] = context.filesDir.path
                environment()["TMPDIR"] = context.cacheDir.path
                environment() += environment
            }
        var process: Process? = null
        try {
            withContext(io) { process = builder.start() }
        } catch (e: CancellationException) {
            process?.destroy() // it can have started before the cancellation was noticed
            throw e
        }
        return RunningProcess(checkNotNull(process), program, onLine, ::kill)
    }

    /** Runs a program that ends by itself, and stops it if it does not. Fails with [IOException]. */
    suspend fun run(program: String, vararg arguments: String): Finished {
        val output = Collections.synchronizedList(mutableListOf<String>())
        val process = start(program, arguments.toList()) { output += it }
        try {
            val exitCode = process.awaitExit(RUN_TIMEOUT_MILLIS) ?: throw IOException("$program did not end")
            return Finished(exitCode, output.toList())
        } finally {
            process.stop()
        }
    }

    private fun kill(pid: Int) {
        try {
            Os.kill(pid, OsConstants.SIGKILL)
        } catch (e: ErrnoException) {
            if (e.errno != OsConstants.ESRCH) throw IOException(e) // ESRCH: it has just ended by itself
        }
    }

    private companion object {
        const val RUN_TIMEOUT_MILLIS = 10_000L
    }
}
