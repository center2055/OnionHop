package io.github.center2055.onionhop.connect

import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.net.NetworkMonitor
import io.github.center2055.onionhop.net.NetworkStatus
import io.github.center2055.onionhop.net.whileOn
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull

internal enum class ScanPhase {
    /** Nobody has started a scan yet, or it was stopped before it knew the bridges. */
    READY,
    RUNNING,

    /** All bridges were asked, or enough of them answered. */
    DONE,
    STOPPED,
    OFFLINE,

    /** The Wi-Fi shows a sign-in page first, or a censor makes Android believe that. */
    SIGN_IN,
    NETWORK_CHANGED,
}

/**
 * The latest scan. [total] is how many bridges there were to ask, 0 until that is known. [ignoresSignIn]: the user
 * wanted it also behind what looks like a sign-in page.
 */
internal data class ScanState(
    val phase: ScanPhase = ScanPhase.READY,
    val total: Int = 0,
    val results: List<CheckedBridge> = emptyList(),
    val ignoresSignIn: Boolean = false,
) {
    val isRunning: Boolean get() = phase == ScanPhase.RUNNING

    /** Fastest first. */
    val answers: List<CheckedBridge> get() = results.filter { it.answered }.sortedBy { it.millis ?: Long.MAX_VALUE }

    /**
     * All were asked and none answered. Who has scanned behind a sign-in page on purpose needs to know that too,
     * because there may be no such page, only a censor.
     */
    val foundNothing: Boolean
        get() = answers.isEmpty() && (phase == ScanPhase.DONE || phase == ScanPhase.SIGN_IN && ignoresSignIn)

    /** There were bridges that hide Tor, but only vanilla ones answered. */
    val foundOnlyVanilla: Boolean
        get() = phase == ScanPhase.DONE && answers.isNotEmpty() && answers.none { it.bridge.transport.isPluggable } &&
            results.any { it.bridge.transport.isPluggable }

    /** Without the silent ones if the network was in the way, because then silence says nothing about a bridge. */
    val reliable: List<CheckedBridge>
        get() = if (phase == ScanPhase.DONE || phase == ScanPhase.STOPPED) results else answers
}

/**
 * Runs one scan at a time for a screen, which has to [stop] it when nobody looks any more. [scope] must run one
 * coroutine at a time, and [start] and [stop] must be called from there. [onEnd] gets every scan that had begun, except
 * one that was stopped before it knew the bridges.
 */
internal class ScanRunner(
    servers: ServerCheck,
    private val networks: NetworkMonitor,
    private val scope: CoroutineScope,
    private val log: (String) -> Unit,
    private val onEnd: (ScanState) -> Unit = {},
) {
    private val scan = BridgeScan(servers)
    private var job: Job? = null
    private val _state = MutableStateFlow(ScanState())
    val state: StateFlow<ScanState> = _state.asStateFlow()

    /** Ends when [enough] bridges have answered. [ignoresSignIn]: also behind what looks like a sign-in page. */
    fun start(enough: Int = Int.MAX_VALUE, ignoresSignIn: Boolean = false, bridges: suspend () -> List<BridgeLine>) {
        if (state.value.isRunning) return
        _state.value = ScanState(ScanPhase.RUNNING, ignoresSignIn = ignoresSignIn)
        job = scope.launch {
            withTimeoutOrNull(FIRST_ANSWER_MILLIS) { networks.status.first { it is NetworkStatus.Online } }
            val network = networks.status.value
            end(
                when {
                    network !is NetworkStatus.Online -> ScanPhase.OFFLINE
                    network.captivePortal && !ignoresSignIn -> ScanPhase.SIGN_IN
                    else -> scanOn(network, bridges(), enough)
                },
            )
        }
    }

    fun stop() {
        if (!state.value.isRunning) return
        job?.cancel()
        // "Checked 0 of 0" would sound as if the app knew no bridges.
        if (state.value.total == 0) _state.value = ScanState() else end(ScanPhase.STOPPED)
    }

    private suspend fun scanOn(network: NetworkStatus.Online, bridges: List<BridgeLine>, enough: Int): ScanPhase {
        _state.update { it.copy(total = bridges.size) }
        val sameNetwork = { status: NetworkStatus -> status is NetworkStatus.Online && status.id == network.id }
        val finished = networks.whileOn(network, sameNetwork) {
            scan.check(bridges, enough).collect { result -> _state.update { it.copy(results = it.results + result) } }
        } != null
        // Without a network everything fails at once, so the scan can be through before its loss is certain.
        val now = networks.status.value
        return when {
            now !is NetworkStatus.Online -> ScanPhase.OFFLINE
            !finished || now.id != network.id -> ScanPhase.NETWORK_CHANGED
            now.captivePortal && state.value.answers.isEmpty() -> ScanPhase.SIGN_IN
            else -> ScanPhase.DONE
        }
    }

    private fun end(phase: ScanPhase) {
        val ended = state.value.copy(phase = phase)
        _state.value = ended
        log("Checked ${ended.results.size} of ${ended.total} bridges, ${ended.answers.size} answered: $phase")
        onEnd(ended)
    }

    private companion object {
        /** Android tells the network a moment after the app has started. */
        const val FIRST_ANSWER_MILLIS = 1_000L
    }
}
