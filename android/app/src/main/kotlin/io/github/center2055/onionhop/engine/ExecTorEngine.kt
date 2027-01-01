package io.github.center2055.onionhop.engine

import android.content.Context
import android.os.Build
import android.os.Process
import android.os.SystemClock
import android.system.Os
import io.github.center2055.onionhop.core.Attempt
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.core.text.LogRedactor
import io.github.center2055.onionhop.core.tor.NewIdentityLimit
import io.github.center2055.onionhop.core.tor.TorExitCause
import io.github.center2055.onionhop.core.tor.TorrcConfig
import io.github.center2055.onionhop.core.tor.TorrcWriter
import io.github.center2055.onionhop.core.tor.hasExitIn
import java.io.IOException
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull

/** Runs the Tor program of the Tor Project as a child process. [onLog] gets its output, already redacted. */
class ExecTorEngine(
    context: Context,
    private val onLog: (String) -> Unit,
    private val io: CoroutineDispatcher = Dispatchers.IO,
) : TorEngine {
    private val runner = ProcessRunner(context, io)
    private val files = TorFiles(context)
    private val starting = Mutex()
    private var current: TorSession? = null

    override suspend fun checkBinary(): String {
        val result = try {
            runner.run(TOR, "--version")
        } catch (e: IOException) {
            throw wrongBinary(e.message, emptyList(), e)
        }
        return result.output.firstOrNull { it.startsWith(VERSION_PREFIX) }?.takeIf { result.exitCode == 0 }
            ?: throw wrongBinary("exit code ${result.exitCode}", result.output.map(LogRedactor::redact))
    }

    override suspend fun start(
        attempt: Attempt,
        socksPort: Int,
        exitCountry: String?,
        networkEnabled: Boolean,
        proxyEnabled: Boolean,
        proxyAllowLan: Boolean,
        proxySocksPort: Int,
        proxyHttpPort: Int,
    ): TorSession = starting.withLock {
        // Without this, an attempt that has run out of bridges would quietly show plain Tor to the network.
        require((attempt.transport == Transport.DIRECT) == attempt.bridges.isEmpty()) { "Bridges and transport differ" }
        val torrc = TorrcWriter.write(
            TorrcConfig(
                dataDirectory = files.data.path,
                geoIpFile = files.geoIp.path,
                controlSocket = files.controlSocket.path,
                cookieFile = files.cookie.path,
                lyrebird = runner.pathOf(LYREBIRD),
                ownerPid = Process.myPid(),
                socksPort = socksPort,
                proxyEnabled = proxyEnabled,
                proxyAllowLan = proxyAllowLan,
                proxySocksPort = proxySocksPort,
                proxyHttpPort = proxyHttpPort,
                bridges = attempt.bridges,
                exitCountry = exitCountry,
                networkEnabled = networkEnabled,
            ),
        )
        current?.stop()
        withContext(io) { files.prepare(torrc) }

        val output = RecentLines()
        val process = try {
            runner.start(TOR, listOf("-f", files.torrc.path)) { line ->
                val redacted = LogRedactor.redact(line)
                output += redacted
                onLog(redacted)
            }
        } catch (e: IOException) {
            throw wrongBinary(e.message, emptyList(), e)
        }
        openSession(process, socksPort, output).also { current = it }
    }

    override suspend fun hasExitIn(country: String): Boolean = withContext(io) {
        try {
            files.relayList.useLines { relays -> files.geoIp.useLines { hasExitIn(country, relays, it) } }
        } catch (_: IOException) {
            true
        }
    }

    private suspend fun openSession(process: RunningProcess, socksPort: Int, output: RecentLines): TorSession {
        var controller: TorController? = null
        var session: TorSession? = null
        try {
            val cookie = awaitCookie(process)
            val connection = LocalControlConnection(files.controlSocket.path)
            controller = TorController(connection, NewIdentityLimit(SystemClock::elapsedRealtime), io)
            controller.open(cookie)
            session = ExecTorSession(process, controller, controller.processId())
            return session
        } catch (e: IOException) {
            throw startFailure(process, socksPort, output, e)
        } finally {
            if (session == null) {
                controller?.close()
                process.stop()
            }
        }
    }

    /** Waits until Tor listens on its control socket. */
    private suspend fun awaitCookie(process: RunningProcess): ByteArray = withContext(io) {
        withTimeoutOrNull(CONTROL_TIMEOUT_MILLIS) {
            while (!files.isControlReady()) {
                if (!process.isRunning) throw IOException("Tor has ended")
                delay(CONTROL_POLL_MILLIS)
            }
            files.cookie.readBytes()
        } ?: throw IOException("Tor has not opened its control socket")
    }

    private suspend fun startFailure(
        process: RunningProcess,
        socksPort: Int,
        output: RecentLines,
        cause: IOException,
    ): TorStartException {
        // Tor first closes the control socket and then says why and ends.
        val exitCode = process.awaitExit(EXIT_TIMEOUT_MILLIS)
        val log = output.toList()
        if (exitCode == null) return TorStartException.NoAnswer(log, cause)
        return when (TorExitCause.of(log)) {
            TorExitCause.PORT_IN_USE -> TorStartException.PortInUse(TorExitCause.portInUse(log) ?: socksPort, log)
            TorExitCause.CONFIG_REFUSED -> TorStartException.ConfigRefused(log)
            TorExitCause.WRONG_BINARY -> wrongBinary("exit code $exitCode", log)
            TorExitCause.OTHER -> TorStartException.Ended(exitCode, log)
        }
    }

    private fun wrongBinary(problem: String?, log: List<String>, cause: IOException? = null): TorStartException {
        val device = "device ${Build.SUPPORTED_ABIS.joinToString()}, kernel ${Os.uname().machine}"
        return TorStartException.WrongBinary("$problem, $device", log, cause)
    }

    private companion object {
        const val TOR = "libTor.so"
        const val LYREBIRD = "libLyrebird.so"
        const val VERSION_PREFIX = "Tor version "
        const val CONTROL_TIMEOUT_MILLIS = 10_000L
        const val CONTROL_POLL_MILLIS = 50L
        const val EXIT_TIMEOUT_MILLIS = 1_000L
    }
}

private class ExecTorSession(
    private val process: RunningProcess,
    private val controller: TorController,
    private val pid: Int?,
) : TorSession {
    override val bootstrap = controller.bootstrap
    override val events = controller.events

    override suspend fun awaitExit() = process.exit.await()
    override suspend fun setExitCountry(country: String?) = controller.setExitCountry(country)
    override suspend fun newIdentity() = controller.newIdentity()
    override suspend fun route() = controller.route()
    override suspend fun circuitsTo(server: String) = controller.circuitsTo(server)
    override suspend fun routeFrom(exit: String, circuits: Set<String>) = controller.routeFrom(exit, circuits)
    override suspend fun countryOf(ip: String) = controller.countryOf(ip)
    override suspend fun setNetworkEnabled(enabled: Boolean) = controller.setNetworkEnabled(enabled)

    override suspend fun stop() {
        process.stop(pid) {
            try {
                controller.shutdown()
            } catch (_: IOException) {
                // It no longer answers, so the harder ways follow.
            }
        }
        controller.close()
    }
}

/** The end of Tor's output, for the case that it does not start. */
private class RecentLines {
    private val lines = ArrayDeque<String>()

    @Synchronized
    operator fun plusAssign(line: String) {
        if (lines.size == MAX_LINES) lines.removeFirst()
        lines += line
    }

    @Synchronized
    fun toList(): List<String> = lines.toList()

    private companion object {
        const val MAX_LINES = 50
    }
}
