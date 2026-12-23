package io.github.center2055.onionhop.ui.bridge

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import io.github.center2055.onionhop.connect.LastChecks
import io.github.center2055.onionhop.connect.ScanRunner
import io.github.center2055.onionhop.connect.ScanState
import io.github.center2055.onionhop.connect.ServerCheck
import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.core.bridge.CheckMemory
import io.github.center2055.onionhop.core.bridge.LastCheck
import io.github.center2055.onionhop.net.NetworkMonitor
import kotlinx.coroutines.flow.StateFlow

/** Checks the user's own bridges and keeps what came out in [lastChecks]. */
internal class OwnBridgesViewModel(
    private val lastChecks: LastChecks,
    servers: ServerCheck,
    networks: NetworkMonitor,
    log: (String) -> Unit,
) : ViewModel() {
    private val runner = ScanRunner(servers, networks, viewModelScope, log, ::remember)
    val scan: StateFlow<ScanState> = runner.state
    val checks: StateFlow<CheckMemory> = lastChecks.memory

    /** All of them, because the user wants to know it of each. */
    fun check(bridges: List<BridgeLine>, ignoresSignIn: Boolean) = runner.start(ignoresSignIn = ignoresSignIn) { bridges }

    fun stop() = runner.stop()

    /** Not at once when a bridge is deleted, because the user can still take that back. */
    fun forgetAllBut(bridges: List<BridgeLine>) = lastChecks.change { it.onlyFor(bridges) }

    private fun remember(scan: ScanState) {
        val now = System.currentTimeMillis()
        val checks = scan.reliable.associate { it.bridge to LastCheck(now, it.answered, it.millis) }
        lastChecks.change { it.with(checks) }
    }

    /** The screen may be gone before it could stop the check. */
    override fun onCleared() = runner.stop()
}

/** Those of [bridges] that are probably dead. None if nothing answered at all: then the network blocks the check. */
internal fun ScanState.silentAmong(bridges: List<BridgeLine>): List<BridgeLine> {
    if (isRunning || answers.isEmpty()) return emptyList()
    val silent = reliable.filterNot { it.answered }.mapTo(HashSet()) { it.bridge }
    return bridges.filter(silent::contains)
}
