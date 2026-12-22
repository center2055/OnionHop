package io.github.center2055.onionhop.vpn

import io.github.center2055.onionhop.ExitInfo
import io.github.center2055.onionhop.net.ExitLookup
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.channels.ReceiveChannel
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.filter
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.onStart
import kotlinx.coroutines.flow.receiveAsFlow
import kotlinx.coroutines.launch

/** While connected: changes the exit when the user asks for it, and keeps the shown exit true. */
internal class ExitFollower(
    private val session: TorSession,
    private var country: String?,
    private val exits: ExitLookup,
    private val show: (ExitInfo?) -> Unit,
) {
    private val changes = Channel<Unit>(Channel.CONFLATED)

    suspend fun follow(options: Flow<VpnOptions>, identityRequests: ReceiveChannel<Unit>): Unit = coroutineScope {
        launch {
            for (request in identityRequests) {
                session.newIdentity()
                changes.trySend(Unit)
            }
        }
        launch {
            options.map { it.exitCountry }.filter { it != country }.collect { chosen ->
                session.setExitCountry(chosen)
                country = chosen
                changes.trySend(Unit)
            }
        }
        changes.receiveAsFlow().onStart { emit(Unit) }.collectLatest {
            show(null)
            keepLookingUp()
        }
    }

    private suspend fun keepLookingUp() {
        var misses = 0
        while (true) {
            val ip = exits.exitIp(session.socksPort)
            if (ip != null) {
                misses = 0
                show(ExitInfo(ip, session.countryOf(ip)))
                delay(REFRESH_MILLIS)
            } else {
                delay(RETRY_MILLIS[misses.coerceAtMost(RETRY_MILLIS.lastIndex)])
                misses++
            }
        }
    }

    private companion object {
        /** Tor moves to a new route about this often. */
        const val REFRESH_MILLIS = 600_000L
        val RETRY_MILLIS = longArrayOf(10_000, 30_000, 60_000, REFRESH_MILLIS)
    }
}
