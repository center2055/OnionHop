package io.github.center2055.onionhop.vpn

import io.github.center2055.onionhop.ExitInfo
import io.github.center2055.onionhop.net.ExitLookup
import kotlin.time.Duration
import kotlin.time.Duration.Companion.seconds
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
    /** Each with the time that Tor still needs for it. */
    private val changes = Channel<Duration>(Channel.CONFLATED)

    suspend fun follow(options: Flow<VpnOptions>, identityRequests: ReceiveChannel<Unit>): Unit = coroutineScope {
        launch {
            for (request in identityRequests) {
                val wait = session.newIdentity()
                changes.trySend(if (wait.isPositive()) wait + SAFETY_MARGIN else wait)
            }
        }
        launch {
            options.map { it.exitCountry }.filter { it != country }.collect { chosen ->
                session.setExitCountry(chosen)
                country = chosen
                changes.trySend(Duration.ZERO)
            }
        }
        changes.receiveAsFlow().onStart { emit(Duration.ZERO) }.collectLatest { wait ->
            show(null)
            // Until then a lookup would find the old exit.
            delay(wait)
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
        /** Tor counts in whole seconds. */
        val SAFETY_MARGIN = 1.seconds

        /** Tor moves to a new route about this often. */
        const val REFRESH_MILLIS = 600_000L
        val RETRY_MILLIS = longArrayOf(10_000, 30_000, 60_000, REFRESH_MILLIS)
    }
}
