package io.github.center2055.onionhop.net

import io.github.center2055.onionhop.net.NetworkStatus.Offline
import io.github.center2055.onionhop.net.NetworkStatus.Online
import kotlinx.coroutines.cancelChildren
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.selects.select
import kotlinx.coroutines.withTimeoutOrNull

/**
 * Waits for a network on which connecting to Tor has a chance, so that no attempt is wasted without one. [awaitAlarm]
 * returns after that many milliseconds even if the phone sleeps.
 */
class UsableNetwork(
    private val networks: NetworkMonitor,
    private val awaitAlarm: suspend (millis: Long) -> Unit,
) {
    private var triedPortal: Long? = null

    /** Calls [onWaiting] if there is no such network yet. */
    suspend fun await(onWaiting: () -> Unit): Online {
        withTimeoutOrNull(FIRST_ANSWER_MILLIS) { networks.status.first(::isUsable) }
        while (true) {
            val status = networks.status.value
            if (status is Online && isUsable(status)) return status
            onWaiting()
            when (status) {
                Offline -> networks.status.first { it is Online }
                is Online -> awaitSignIn(status)
            }
        }
    }

    /** A censor that answers Android's internet test itself looks like a sign-in page. So do not wait for ever. */
    private suspend fun awaitSignIn(portal: Online) = coroutineScope {
        val patienceIsOver = launch {
            withTimeoutOrNull(SIGN_IN_PATIENCE_MILLIS) { awaitAlarm(SIGN_IN_PATIENCE_MILLIS) }
        }
        val changed = launch { networks.status.first { it != portal } }
        select {
            changed.onJoin {}
            patienceIsOver.onJoin { triedPortal = portal.id }
        }
        coroutineContext.cancelChildren()
    }

    private fun isUsable(status: NetworkStatus): Boolean =
        status is Online && (!status.captivePortal || status.id == triedPortal)

    private companion object {
        const val FIRST_ANSWER_MILLIS = 1_000L
        const val SIGN_IN_PATIENCE_MILLIS = 60_000L
    }
}
