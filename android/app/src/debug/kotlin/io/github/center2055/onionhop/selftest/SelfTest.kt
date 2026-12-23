package io.github.center2055.onionhop.selftest

import android.content.Context
import android.net.LocalSocket
import android.net.LocalSocketAddress
import android.os.Build
import android.os.Process as AndroidProcess
import android.system.Os
import io.github.center2055.onionhop.hev.TProxyService
import java.io.File
import java.util.concurrent.TimeUnit

/** Whether this device can run what OnionHop is made of. Needs no internet. */
class SelfTest(private val context: Context) {
    data class Result(val name: String, val ok: Boolean, val detail: String)

    private val lib = context.applicationInfo.nativeLibraryDir

    val device: String
        get() = "Android ${Build.VERSION.RELEASE} (API ${Build.VERSION.SDK_INT}), ${Os.uname().machine}, " +
            Build.SUPPORTED_ABIS.joinToString()

    fun all(): List<Result> = listOf(torVersion(), lyrebirdVersion(), torControl(), tunnelLibrary())

    fun torVersion() = step("Run Tor") {
        val out = run("$lib/libTor.so", "--version")
        check("Tor version 0.4" in out) { out }
        out.lineSequence().first()
    }

    fun lyrebirdVersion() = step("Run the bridge helper") {
        val out = run("$lib/libLyrebird.so", "-version")
        check(out.startsWith("lyrebird")) { out }
        out.trim()
    }

    /** Starts Tor without network and asks for its version over the unix control socket. */
    fun torControl() = step("Talk to Tor") {
        val ipc = File(context.filesDir, "selftest-ipc").apply { deleteRecursively(); mkdirs() }
        Os.chmod(ipc.path, 448) // 0700, or Tor refuses the socket
        val data = File(context.noBackupFilesDir, "selftest-tor").apply { mkdirs() }
        val control = File(ipc, "control").path
        val cookie = File(ipc, "cookie")
        val torrc = File(ipc, "torrc").apply {
            writeText(
                "DataDirectory ${data.path}\nDisableNetwork 1\nLog notice stdout\nSocksPort 0\n" +
                    "ControlPort unix:$control\nCookieAuthentication 1\nCookieAuthFile ${cookie.path}\n" +
                    "__OwningControllerProcess ${AndroidProcess.myPid()}\n",
            )
        }
        val log = StringBuffer()
        val process = start("$lib/libTor.so", "-f", torrc.path)
        val reader = Thread { runCatching { process.inputStream.bufferedReader().forEachLine { log.appendLine(it) } } }
        reader.start()
        try {
            val deadline = System.nanoTime() + TimeUnit.SECONDS.toNanos(10)
            while (!File(control).exists() || cookie.length() != 32L) {
                check(process.isAlive) { "Tor ended with ${process.exitValue()}\n$log" }
                check(System.nanoTime() < deadline) { "No control socket\n$log" }
                Thread.sleep(50)
            }
            LocalSocket().use { socket ->
                socket.connect(LocalSocketAddress(control, LocalSocketAddress.Namespace.FILESYSTEM))
                val input = socket.inputStream.bufferedReader()
                val hex = cookie.readBytes().joinToString("") { "%02x".format(it) }
                socket.outputStream.write("AUTHENTICATE $hex\r\n".toByteArray())
                val auth = input.readLine()
                check(auth == "250 OK") { "AUTHENTICATE: $auth" }
                socket.outputStream.write("GETINFO version\r\nSIGNAL HALT\r\n".toByteArray())
                input.readLine()
            }
        } finally {
            if (!process.waitFor(5, TimeUnit.SECONDS)) process.destroy()
            ipc.deleteRecursively()
        }
    }

    fun tunnelLibrary() = step("Load the tunnel") {
        check(!TProxyService.TProxyIsRunning()) { "already running" }
        "stats " + TProxyService.TProxyGetStats().joinToString()
    }

    private fun start(vararg command: String): Process = ProcessBuilder(*command).directory(File(lib))
        .redirectErrorStream(true)
        .apply {
            environment()["HOME"] = context.filesDir.path
            environment()["TMPDIR"] = context.cacheDir.path
        }
        .start()

    private fun run(vararg command: String): String {
        val process = start(*command)
        val out = process.inputStream.bufferedReader().readText()
        val code = process.waitFor()
        check(code == 0) { "exit code $code\n$out" }
        return out
    }

    companion object {
        fun step(name: String, block: () -> String): Result = try {
            Result(name, true, block())
        } catch (e: Throwable) { // a missing library is an Error, and the result is the point here
            Result(name, false, "${e.javaClass.simpleName}: ${e.message}")
        }
    }
}
