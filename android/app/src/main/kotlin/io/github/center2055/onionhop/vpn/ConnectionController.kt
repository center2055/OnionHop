package io.github.center2055.onionhop.vpn

import io.github.center2055.onionhop.ConnectionState
import io.github.center2055.onionhop.FailReason
import io.github.center2055.onionhop.engine.RouteHop
import io.github.center2055.onionhop.net.AppNames
import io.github.center2055.onionhop.net.ExitLookup
import io.github.center2055.onionhop.net.NetworkMonitor
import io.github.center2055.onionhop.net.SocksPort
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.async
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withTimeoutOrNull

/** Everything a connection is made of. */
class ConnectionParts(
    val connector: Connector,
    val tunnel: TunSession,
    val networks: NetworkMonitor,
    val names: AppNames,
    val exits: ExitLookup,
    val options: Flow<VpnOptions>,
    val memory: ConnectionMemory,
    val socksPort: SocksPort,
    val standby: Standby,
    /** Which start of the phone this is. */
    val bootCount: () -> Int,
    val elapsedRealtime: () -> Long,
    val log: (String) -> Unit,
    /** Creates the mode strategy for each run. Tests may replace it; production uses the factory as is. */
    val strategies: ConnectionStrategyFactory = ConnectionStrategyFactory(),
)

enum class ConnectTrigger {
    /** Somebody pressed Connect and is looking at the screen. */
    USER,

    /**
     * Always-on VPN, a restart of the phone or of this process. Nobody is watching, so it keeps trying, and it
     * blocks the internet meanwhile.
     */
    SYSTEM,
}

/**
 * Owns the connection and its [state]. One coroutine takes all commands in order, so pressing buttons quickly or
 * Android starting the service twice does no harm.
 *
 * [scope] must run one coroutine at a time (`limitedParallelism(1)`): the state is written without locks.
 */
class ConnectionController(private val parts: ConnectionParts, private val scope: CoroutineScope) {
    private sealed interface Command {
        data class Connect(val trigger: ConnectTrigger) : Command
        data class End(val state: ConnectionState) : Command
        data object AskPermission : Command
        data object Reconnect : Command
        data object NewIdentity : Command
        data class ServiceStarted(val host: ConnectionHost, val startId: Int) : Command
        data class ServiceGone(val host: ConnectionHost) : Command
    }

    private val commands = Channel<Command>(Channel.UNLIMITED)
    private val _state = MutableStateFlow<ConnectionState>(ConnectionState.Off)
    private val _systemVpn = MutableStateFlow(SystemVpn())
    private val host = MutableStateFlow<ConnectionHost?>(null)
    private var startId = 0
    private var run: ConnectionRun? = null
    private var runJob: Job? = null

    /** Held by a run until its Tor has really ended, which goes on for a moment after the run was cancelled. */
    private val oneRun = Mutex()

    /** Keeps the tunnel as the settings want it after a run has given up and left it open. */
    private var tunnelJob: Job? = null

    /** Somebody relies on this connection without looking, so a reconnect must not make it give up. */
    private var startedBySystem = false

    val state: StateFlow<ConnectionState> = _state.asStateFlow()

    /** As of the last start of the service. */
    val systemVpn: StateFlow<SystemVpn> = _systemVpn.asStateFlow()

    /**
     * Whether there is a connection to restore after the process or the app was replaced. Not after a restart of the
     * phone: by then the user may have chosen another VPN, and restoring would end that.
     */
    val wanted: Boolean get() = parts.memory.wantedInBoot == parts.bootCount()

    init {
        scope.launch {
            for (command in commands) handle(command)
        }
    }

    /**
     * The service that the mode needs must be permitted and started right after. While a connection is being made
     * this only ends a pause between two attempts.
     */
    fun connect(trigger: ConnectTrigger) = send(Command.Connect(trigger))

    /** Starts over with the current settings and keeps an open tunnel. Does nothing without a connection. */
    fun reconnect() = send(Command.Reconnect)
    fun disconnect() = send(Command.End(ConnectionState.Off))
    fun newIdentity() = send(Command.NewIdentity)

    /** The route to the exit that the state names, or if it names none, the newest one. Empty without a connection. */
    suspend fun route(): List<RouteHop> = scope.async { run?.route().orEmpty() }.await()

    /** What the apps have moved since the tunnel was opened. Connecting again does not start it over. */
    suspend fun traffic(): TrafficReading =
        scope.async { TrafficReading(parts.tunnel.traffic(), parts.elapsedRealtime()) }.await()

    fun permissionNeeded() = send(Command.AskPermission)
    fun permissionRefused(reason: FailReason) = send(Command.End(failed(reason)))

    fun revoked() = send(Command.End(failed(FailReason.VPN_TURNED_OFF)))
    fun serviceStarted(host: ConnectionHost, startId: Int) = send(Command.ServiceStarted(host, startId))
    fun serviceGone(host: ConnectionHost) = send(Command.ServiceGone(host))

    private fun send(command: Command) {
        commands.trySend(command)
    }

    private val isRunning: Boolean get() = runJob?.isActive == true
    private val isIdle: Boolean get() = !isRunning && !parts.tunnel.isOpen

    private suspend fun handle(command: Command) {
        when (command) {
            is Command.Connect -> {
                if (command.trigger == ConnectTrigger.SYSTEM) startedBySystem = true
                if (isRunning) run?.retryNow() else start()
            }
            is Command.End -> end(command.state)
            Command.AskPermission -> if (isIdle) _state.value = ConnectionState.NeedsPermission
            Command.Reconnect -> if (isRunning) {
                runJob?.cancel()
                start()
            }
            Command.NewIdentity -> run?.newIdentity()
            is Command.ServiceStarted -> {
                host.value = command.host
                startId = command.startId
                _systemVpn.value = command.host.systemVpn
                if (isIdle) release()
            }
            is Command.ServiceGone -> if (host.value === command.host) {
                host.value = null
                if (!isIdle) {
                    parts.log("The connection service ended")
                    end(ConnectionState.Off)
                }
            }
        }
    }

    private fun start() {
        parts.memory.wantedInBoot = parts.bootCount()
        _state.value = ConnectionState.Preparing(parts.tunnel.isOpen)
        tunnelJob?.cancel()
        val trigger = if (startedBySystem) ConnectTrigger.SYSTEM else ConnectTrigger.USER
        val next = ConnectionRun(parts, host, _state, trigger)
        run = next
        runJob = scope.launch {
            oneRun.withLock { giveUp(next, next.run()) }
        }
    }

    private suspend fun giveUp(run: ConnectionRun, failure: ConnectionState.Failed) {
        parts.log("Giving up: ${failure.reason}")
        if (!failure.holdsTraffic) {
            forget()
            parts.tunnel.close()
        }
        _state.value = failure
        if (failure.holdsTraffic) tunnelJob = scope.launch { run.followSettings() } else release()
    }

    private suspend fun end(state: ConnectionState) {
        forget()
        tunnelJob?.cancel()
        if (!isIdle) {
            parts.log("Disconnecting")
            _state.value = ConnectionState.Disconnecting
            runJob?.cancel()
            withTimeoutOrNull(DISCONNECT_LIMIT_MILLIS) {
                parts.tunnel.close()
                oneRun.withLock {} // Waits for all runs. A new one starts only after this command.
            }
        }
        _state.value = state
        release()
    }

    private fun forget() {
        parts.memory.wantedInBoot = null
        startedBySystem = false
    }

    private fun release() {
        parts.socksPort.release()
        host.value?.release(startId)
        host.value = null
    }

    private companion object {
        const val DISCONNECT_LIMIT_MILLIS = 5_000L

        fun failed(reason: FailReason) = ConnectionState.Failed(
            reason = reason, furthestPercent = 0, transport = null, attempts = 0, holdsTraffic = false,
        )
    }
}
