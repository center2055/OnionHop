package io.github.center2055.onionhop.net

import kotlinx.coroutines.async
import kotlinx.coroutines.cancelChildren
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.selects.select
import kotlinx.coroutines.withTimeoutOrNull

/** The connection of the phone itself, never the VPN. */
interface NetworkMonitor {
    val status: StateFlow<NetworkStatus>
}

sealed interface NetworkStatus {
    data object Offline : NetworkStatus

    /**
     * Android's own internet test is not part of this: it asks servers that some countries block.
     * [captivePortal]: the Wi-Fi shows a sign-in page first.
     */
    data class Online(val id: Long, val captivePortal: Boolean = false) : NetworkStatus
}

/** Runs [block], but cancels it and returns null once the phone has left [network], as [same] defines it. */
suspend fun <T : Any> NetworkMonitor.whileOn(
    network: NetworkStatus.Online,
    same: (NetworkStatus) -> Boolean = { it == network },
    block: suspend () -> T,
): T? = coroutineScope {
    val work = async { block() }
    val left = launch { awaitLeft(same) }
    val result = select<T?> {
        work.onAwait { it }
        left.onJoin { null }
    }
    coroutineContext.cancelChildren()
    result
}

/** A switch from Wi-Fi to mobile data often passes through a moment without any network, so wait that out. */
private suspend fun NetworkMonitor.awaitLeft(same: (NetworkStatus) -> Boolean) {
    do {
        status.first { !same(it) }
        val back = withTimeoutOrNull(SETTLE_MILLIS) { status.first(same) }
    } while (back != null)
}

private const val SETTLE_MILLIS = 1_000L
