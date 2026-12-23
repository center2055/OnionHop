package io.github.center2055.onionhop.vpn

import android.os.Process
import io.github.center2055.onionhop.hev.TProxyService
import java.io.File
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull

class HevEngine(
    private val configFile: File,
    private val memory: VpnMemory,
    private val worker: CoroutineDispatcher = Dispatchers.IO,
) : TunnelEngine {
    override val isRunning: Boolean get() = TProxyService.TProxyIsRunning()

    override suspend fun start(tunFd: Int, socksPort: Int): Boolean {
        val started = withContext(worker) {
            val epoch = HevEpoch.after(memory.tunnelEpoch)
            memory.tunnelEpoch = epoch
            configFile.writeText(hevConfig(socksPort, epoch))
            TProxyService.TProxyStartService(configFile.path, tunFd)
        }
        // The library says "started" before it has read the file, so ask again when it has.
        delay(START_CHECK_MILLIS)
        return started && isRunning
    }

    override suspend fun stop() = withContext(NonCancellable) {
        val stopping = launch(worker) { TProxyService.TProxyStopService() }
        val stopped = withTimeoutOrNull(STOP_LIMIT_MILLIS) { stopping.join() }
        // The interface must not be closed under a running engine, and left open it blocks the whole phone. Ending
        // the process is the only way out; Android starts the service again if the user still wants a connection.
        if (stopped == null) Process.killProcess(Process.myPid())
    }

    override fun answerNames(on: Boolean) = TProxyService.TProxyAnswerNames(on)

    override fun traffic(): Traffic {
        val (_, sent, _, received) = TProxyService.TProxyGetStats()
        return Traffic(sent, received)
    }

    private companion object {
        const val START_CHECK_MILLIS = 300L
        const val STOP_LIMIT_MILLIS = 3_000L
    }
}
