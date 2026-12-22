package io.github.center2055.onionhop.engine

import java.io.IOException
import kotlin.concurrent.thread
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.Deferred
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull

/** A child process whose output is always read: a full pipe would stop it in the middle of its work. */
class RunningProcess(
    private val process: Process,
    name: String,
    private val onLine: (String) -> Unit,
    private val kill: (pid: Int) -> Unit,
) {
    private val ended = CompletableDeferred<Int>()

    init {
        thread(name = "$name output", isDaemon = true) {
            try {
                process.inputStream.bufferedReader().forEachLine(onLine)
            } catch (_: IOException) {
                // destroy() closes the stream while it is being read.
            }
            ended.complete(process.waitFor())
        }
    }

    val isRunning get() = process.isAlive

    /** The exit code, after the last line of output. Death by a signal is 128 plus its number. */
    val exit: Deferred<Int> get() = ended

    /** The exit code, or null if the process is still running after [timeoutMillis]. */
    suspend fun awaitExit(timeoutMillis: Long): Int? = withTimeoutOrNull(timeoutMillis) { exit.await() }

    fun closeInput() {
        try {
            process.outputStream.close()
        } catch (_: IOException) {
            // Already gone, which is what closing is for.
        }
    }

    /**
     * Lets the process end by itself after [ask], then with SIGTERM, then with SIGKILL. The last step needs its [pid],
     * because destroyForcibly() is only another SIGTERM on Android. Goes on to the end if the caller is cancelled.
     */
    suspend fun stop(pid: Int? = null, ask: (suspend () -> Unit)? = null): Unit = withContext(NonCancellable) {
        if (exit.isCompleted) return@withContext
        if (ask != null) {
            val exitCode = withTimeoutOrNull(ASK_TIMEOUT_MILLIS) {
                ask()
                exit.await()
            }
            if (exitCode != null) return@withContext
        }
        process.destroy()
        if (awaitExit(TERM_TIMEOUT_MILLIS) != null || pid == null) return@withContext
        if (process.isAlive) kill(pid)
        awaitExit(KILL_TIMEOUT_MILLIS)
    }

    private companion object {
        const val ASK_TIMEOUT_MILLIS = 3_000L
        const val TERM_TIMEOUT_MILLIS = 2_000L
        const val KILL_TIMEOUT_MILLIS = 1_000L
    }
}
