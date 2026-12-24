package io.github.center2055.onionhop.vpn

import io.github.center2055.onionhop.core.Bootstrap
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.engine.RouteHop
import io.github.center2055.onionhop.net.AppNames
import io.github.center2055.onionhop.net.NetworkMonitor
import io.github.center2055.onionhop.net.NetworkStatus
import kotlin.time.Duration
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.withContext

/** What one call of [FakeConnector.connect] does. */
typealias Attempt = suspend (ConnectRequest, (ConnectProgress) -> Unit) -> ConnectOutcome

/** Plays the given attempts one after the other, then waits like a Tor that gets nowhere. */
class FakeConnector : Connector {
    val requests = mutableListOf<ConnectRequest>()
    val attempts = ArrayDeque<Attempt>()
    var cancelled = 0

    override suspend fun connect(request: ConnectRequest, onProgress: (ConnectProgress) -> Unit): ConnectOutcome {
        requests += request
        val attempt = attempts.removeFirstOrNull() ?: hangs()
        var finished = false
        try {
            return attempt(request, onProgress).also { finished = true }
        } finally {
            if (!finished) cancelled++
        }
    }

    companion object {
        fun attempting(percent: Int, transport: Transport = Transport.OBFS4) = ConnectProgress.Attempting(
            transport, attempt = 1, attempts = 3, Bootstrap(percent, "conn"), lastFailure = null,
        )

        fun hangs(progress: ConnectProgress = attempting(5)): Attempt = { _, report ->
            report(progress)
            awaitCancellation()
        }

        /** Like a Tor that takes a while to end. */
        fun hangsAndStopsAfter(millis: Long, onStopped: () -> Unit): Attempt = { _, report ->
            report(attempting(5))
            try {
                awaitCancellation()
            } finally {
                withContext(NonCancellable) { delay(millis) }
                onStopped()
            }
        }

        fun fails(outcome: ConnectOutcome.Failed, afterMillis: Long = 1_000): Attempt = { _, report ->
            report(attempting(outcome.furthestPercent))
            delay(afterMillis)
            outcome
        }

        fun succeeds(session: FakeSession, afterMillis: Long = 1_000): Attempt = { request, report ->
            report(attempting(50, session.transport))
            request.socksPort.release()
            delay(afterMillis)
            session.socksPort = request.socksPort.number.value
            ConnectOutcome.Ready(session)
        }
    }
}

class FakeSession(
    override val transport: Transport = Transport.OBFS4,
    private val stopMillis: Long = 0,
) : TorSession {
    private val ended = CompletableDeferred<Unit>()
    override var socksPort = 0
    var stopped = false
        private set
    var identities = 0
        private set
    var identityDelay = Duration.ZERO
    val exitCountries = mutableListOf<String?>()
    var route = listOf(RouteHop("guard", "de"), RouteHop("middle", "fr"), RouteHop("exit", "se"))
    var routeToExit = listOf(RouteHop("guard", "de"), RouteHop("other", "pl"), RouteHop("exit", "se"))

    fun die() {
        ended.complete(Unit)
    }

    override suspend fun awaitEnd() = ended.await()
    override suspend fun countryOf(ip: String) = "se"
    override suspend fun route() = route
    override suspend fun circuitsTo(server: String) = setOf(server)
    override suspend fun routeFrom(exit: String, circuits: Set<String>) =
        routeToExit.takeIf { circuits == setOf(EXIT_SERVER) }.orEmpty()

    override suspend fun newIdentity(): Duration {
        identities++
        return identityDelay
    }

    override suspend fun setExitCountry(countryCode: String?) {
        exitCountries += countryCode
    }

    override suspend fun stop() {
        delay(stopMillis)
        stopped = true
    }

    companion object {
        /** Tells the fake exit's address. */
        const val EXIT_SERVER = "check.example.org:443"
    }
}

/** Records in [events] what happens to the interface and the engine, in order. */
class FakeEngine(private val events: MutableList<String>) : TunnelEngine {
    override var isRunning = false
    var works = true
    var breaksWith: Exception? = null
    var startMillis = 0L
    var traffic = Traffic.None

    override suspend fun start(tunFd: Int, socksPort: Int): Boolean {
        events += "start $tunFd on $socksPort"
        delay(startMillis)
        breaksWith?.let { throw it }
        isRunning = works
        return works
    }

    override suspend fun stop() {
        events += "stop"
        isRunning = false
        traffic = Traffic.None
    }

    override fun traffic() = traffic

    override fun answerNames(on: Boolean) {
        events += if (on) NAMES_ON else NAMES_OFF
    }

    companion object {
        const val NAMES_ON = "names on"
        const val NAMES_OFF = "names off"
    }
}

class FakeHost(private val events: MutableList<String>) : TunnelHost {
    override val ownPackage = "own"
    override var systemVpn = SystemVpn()
    var refusal: Established? = null
    val specs = mutableListOf<TunnelSpec>()
    val released = mutableListOf<Int>()

    override fun establish(spec: TunnelSpec): Established {
        refusal?.let { return it }
        specs += spec
        val number = specs.size
        events += "establish $number"
        return Established.Open(
            object : Tun {
                override val fd = number
                override fun close() {
                    events += "close $number"
                }
            },
        )
    }

    override fun release(startId: Int) {
        released += startId
    }
}

class FakeNetworks(initial: NetworkStatus = NetworkStatus.Online(1)) : NetworkMonitor {
    override val status = MutableStateFlow(initial)
}

/** Android with "Private DNS" set to a server if [hasFixedServer]. */
class FakeNames(private val events: MutableList<String>) : AppNames {
    override val hasFixedServer = MutableStateFlow(false)
    var work = false
    var breaksWith: Exception? = null

    override fun work(): Boolean {
        breaksWith?.let { throw it }
        return work
    }

    override fun recheck() {
        events += RECHECK
        breaksWith?.let { throw it }
    }

    companion object {
        const val RECHECK = "recheck"
    }
}

class FakeMemory : ConnectionMemory {
    override var wantedInBoot: Int? = null
}

/** A phone whose clock only the test moves. */
class FakeStandby : Standby {
    val alarms = mutableListOf<Long>()
    val rings = MutableSharedFlow<Unit>()
    val screenOn = MutableSharedFlow<Unit>()
    val awakeFor = mutableListOf<Long>()
    var isAwake = false
        private set

    override suspend fun awaitAlarm(millis: Long) {
        alarms += millis
        rings.first()
    }

    override suspend fun awaitScreenOn() = screenOn.first()

    override fun keepAwake(millis: Long) {
        awakeFor += millis
        isAwake = true
    }

    override fun letSleep() {
        isAwake = false
    }
}
