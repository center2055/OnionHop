package io.github.center2055.onionhop.ui.bridge

import androidx.annotation.StringRes
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.connect.BridgeRefresher
import io.github.center2055.onionhop.connect.BridgeStore
import io.github.center2055.onionhop.connect.RefreshResult
import io.github.center2055.onionhop.connect.RefreshState
import io.github.center2055.onionhop.connect.ScanRunner
import io.github.center2055.onionhop.connect.ScanState
import io.github.center2055.onionhop.connect.ServerCheck
import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.core.bridge.BridgeSelector
import io.github.center2055.onionhop.net.NetworkMonitor
import kotlin.random.Random
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.filter
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch

/** What to scan. Snowflake and meek have a few fixed servers, which Automatic tries anyway. */
internal enum class ScanKind(@StringRes val label: Int, val transports: Set<Transport>) {
    ALL(R.string.scan_all, setOf(Transport.OBFS4, Transport.WEBTUNNEL, Transport.VANILLA)),
    OBFS4(R.string.transport_obfs4, setOf(Transport.OBFS4)),
    WEBTUNNEL(R.string.transport_webtunnel, setOf(Transport.WEBTUNNEL)),
    VANILLA(R.string.transport_vanilla, setOf(Transport.VANILLA)),
}

/**
 * The bridges the app knows: since when, null if they came with it, and what became of the user's last renewal, null
 * once that is out of date.
 */
internal data class KnownLists(
    val renewedAtMillis: Long? = null,
    val state: RefreshState = RefreshState.NOT_CONNECTED,
    val result: RefreshResult? = null,
)

/** Keeps the scan and what it found while the phone is turned. [country] is where the user is. */
internal class ScanViewModel(
    private val bridges: BridgeStore,
    private val refresher: BridgeRefresher,
    private val country: suspend () -> String?,
    servers: ServerCheck,
    networks: NetworkMonitor,
    log: (String) -> Unit,
) : ViewModel() {
    private val runner = ScanRunner(servers, networks, viewModelScope, log)
    private val selector = BridgeSelector(Random.Default)
    val scan: StateFlow<ScanState> = runner.state

    private val _unwanted = MutableStateFlow(emptySet<BridgeLine>())

    /** Bridges that answered, but that the user does not want to save. */
    val unwanted: StateFlow<Set<BridgeLine>> = _unwanted.asStateFlow()

    private val result = MutableStateFlow<RefreshResult?>(null)
    val lists: StateFlow<KnownLists> = combine(refresher.state, result, ::knownLists)
        .stateIn(viewModelScope, SharingStarted.Eagerly, knownLists(refresher.state.value, null))

    init {
        // After a lost connection or the next renewal, the result of the last tap says nothing any more.
        viewModelScope.launch { refresher.state.filter { it != RefreshState.READY }.collect { result.value = null } }
    }

    fun start(kind: ScanKind, ignoresSignIn: Boolean) {
        _unwanted.value = emptySet()
        runner.start(ENOUGH, ignoresSignIn) {
            val known = bridges.load(country())
            val lines = selector.forScan(kind.transports, known.country + known.others)
            // Only who asks for vanilla bridges by name gets them ticked: they do not hide Tor.
            if (kind != ScanKind.VANILLA) _unwanted.value = lines.filterNot { it.transport.isPluggable }.toSet()
            lines
        }
    }

    fun stop() = runner.stop()

    fun want(bridge: BridgeLine, isWanted: Boolean) =
        _unwanted.update { if (isWanted) it - bridge else it + bridge }

    /** Goes on if the user leaves the screen, because it does not depend on the network of the phone. */
    fun renewLists() {
        result.value = null
        viewModelScope.launch {
            val answer = refresher.refreshNow()
            // Otherwise the connection is gone, and "try again later" would be wrong as soon as it is back.
            if (refresher.state.value == RefreshState.READY) result.value = answer
        }
    }

    private fun knownLists(state: RefreshState, result: RefreshResult?) = KnownLists(bridges.renewedAtMillis, state, result)

    private companion object {
        /** More would only show more bridges to the provider: one attempt to connect uses at most six. */
        const val ENOUGH = 10
    }
}
