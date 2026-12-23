package io.github.center2055.onionhop.engine

import java.io.InputStream
import java.io.OutputStream
import java.io.PipedInputStream
import java.io.PipedOutputStream
import java.util.concurrent.CompletableFuture
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class RunningProcessTest {
    /** A process that ends on SIGTERM only if [obeys]. */
    private class FakeProcess(private val obeys: Boolean) : Process() {
        private val exit = CompletableFuture<Int>()
        val output = PipedOutputStream()
        private val outputEnd = PipedInputStream(output)
        var terminated = false

        fun end(code: Int) {
            output.close()
            exit.complete(code)
        }

        override fun getInputStream(): InputStream = outputEnd
        override fun getErrorStream(): InputStream = InputStream.nullInputStream()
        override fun getOutputStream(): OutputStream = OutputStream.nullOutputStream()
        override fun waitFor(): Int = exit.get()
        override fun exitValue(): Int = exit.getNow(null) ?: throw IllegalThreadStateException()
        override fun destroy() {
            terminated = true
            if (obeys) end(143)
        }
    }

    private val killed = mutableListOf<Int>()
    private val lines = mutableListOf<String>()

    private fun running(process: FakeProcess) = RunningProcess(process, "fake", lines::add) { pid ->
        killed += pid
        process.end(137)
    }

    @Test fun `the exit code comes after the last line`() = runBlocking {
        val process = FakeProcess(obeys = true)
        val running = running(process)
        process.output.write("one\ntwo\n".toByteArray())
        assertNull(running.awaitExit(50))
        process.end(1)
        assertEquals(1, running.exit.await())
        assertEquals(listOf("one", "two"), lines)
    }

    @Test fun `asking is enough`() = runBlocking {
        val process = FakeProcess(obeys = true)
        running(process).stop(7) { process.end(0) }
        assertEquals(false, process.terminated)
    }

    @Test fun `terminates at once if there is nothing to ask`() = runBlocking {
        val process = FakeProcess(obeys = true)
        val running = running(process)
        running.stop()
        assertEquals(143, running.exit.await())
        assertEquals(emptyList<Int>(), killed)
    }

    @Test fun `kills what does not listen`() = runBlocking {
        val running = running(FakeProcess(obeys = false))
        running.stop(7)
        assertEquals(137, running.exit.await())
        assertEquals(listOf(7), killed)
    }
}
