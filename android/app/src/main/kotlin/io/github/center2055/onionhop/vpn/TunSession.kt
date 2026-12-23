package io.github.center2055.onionhop.vpn

import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.delay
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull

/** Moves packets between a VPN interface and Tor's SOCKS port. There is one per process. */
interface TunnelEngine {
    val isRunning: Boolean

    /** False if the engine did not come up. */
    suspend fun start(tunFd: Int, socksPort: Int): Boolean

    /** Returns when the engine no longer touches the interface. */
    suspend fun stop()

    /** Whether apps get answers when they ask for names. Also counts for an engine that starts later. */
    fun answerNames(on: Boolean)

    /** Since the last start. Nothing while the engine does not run. */
    fun traffic(): Traffic
}

/** The VPN interface together with the engine that serves it. It lives longer than any single Tor. */
class TunSession(private val engine: TunnelEngine, private val androidShowsVpn: () -> Boolean) {
    /** REPLACED is OPEN, too, but with a new interface in the place of an old one. */
    enum class Result { OPEN, REPLACED, NO_PERMISSION, NO_APPS, NOT_WORKING }

    private data class Settings(val spec: TunnelSpec, val socksPort: Int)

    private val changing = Mutex()
    private var tun: Tun? = null
    private var settings: Settings? = null

    /** Kept until [open] can say so, because a caller that is cancelled meanwhile never hears of it. */
    private var wasReplaced = false
    private var count = TrafficCount()

    /** While this is true, no app in the tunnel reaches the internet without Tor. */
    val isOpen: Boolean get() = tun != null

    /** While names are off, the apps only hear "try later". They never ask anybody else. */
    fun answerNames(on: Boolean) = engine.answerNames(on)

    /** Since the tunnel was opened. A replacement does not start it over. */
    fun traffic(): Traffic = if (isOpen) count.read(engine.traffic()) else Traffic.None

    /**
     * Waits for a change to finish, because the engine stands still for a moment then. Asking also keeps the count
     * right while nobody looks at it: see [TrafficCount].
     */
    suspend fun isWorking(): Boolean = changing.withLock {
        traffic()
        isOpen && engine.isRunning
    }

    /**
     * Opens the tunnel or changes it to [spec] and [socksPort]. The new interface comes up before the old one goes
     * down, so no app gets a direct connection in between. After a failure an interface may remain.
     */
    suspend fun open(host: TunnelHost, spec: TunnelSpec, socksPort: Int): Result = changing.withLock {
        // Without this a cancelled caller could open the tunnel again right after close().
        currentCoroutineContext().ensureActive()
        val wanted = Settings(spec, socksPort)
        if (settings == wanted && engine.isRunning) return opened()

        val next = when (val established = host.establish(spec)) {
            is Established.Open -> established.tun
            Established.NoPermission -> return Result.NO_PERMISSION
            Established.NoApps -> return Result.NO_APPS
        }
        val previous = tun
        tun = next
        settings = wanted
        if (previous != null) {
            wasReplaced = true
            withContext(NonCancellable) {
                stopEngine()
                previous.close()
            }
        }
        if (engine.start(next.fd, socksPort) && awaitVpn()) opened() else Result.NOT_WORKING
    }

    private fun opened(): Result {
        val result = if (wasReplaced) Result.REPLACED else Result.OPEN
        wasReplaced = false
        return result
    }

    suspend fun close() = withContext(NonCancellable) {
        changing.withLock {
            tun?.let {
                stopEngine()
                it.close()
            }
            tun = null
            settings = null
            wasReplaced = false
            count = TrafficCount()
        }
    }

    private suspend fun stopEngine() {
        count.read(engine.traffic())
        engine.stop()
        count.read(Traffic.None)
    }

    private suspend fun awaitVpn(): Boolean = withTimeoutOrNull(VPN_LIMIT_MILLIS) {
        while (!androidShowsVpn()) delay(VPN_POLL_MILLIS)
        true
    } ?: false

    private companion object {
        const val VPN_LIMIT_MILLIS = 5_000L
        const val VPN_POLL_MILLIS = 100L
    }
}
