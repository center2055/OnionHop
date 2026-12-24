package io.github.center2055.onionhop.connect

import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.core.map.CircumventionMap
import io.github.center2055.onionhop.core.map.Collector
import io.github.center2055.onionhop.core.map.Moat
import io.github.center2055.onionhop.core.smart.Risk
import io.github.center2055.onionhop.core.smart.riskOf
import io.github.center2055.onionhop.net.WebRoute
import kotlin.random.Random
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.selects.select
import kotlinx.coroutines.withTimeoutOrNull
import okhttp3.Request

/** Whether the lists can be renewed now. */
internal enum class RefreshState { NOT_CONNECTED, READY, RUNNING }

/** What became of a renewal that the user asked for. */
internal enum class RefreshResult { DONE, UP_TO_DATE, FAILED }

/**
 * Gets newer bridges through the running Tor once a day and when the user asks for it, so that the next connect does
 * not depend on the ones that came with the app. [country] is where the user is, as an upper-case code.
 */
internal class BridgeRefresher(
    private val store: BridgeStore,
    private val country: suspend () -> String?,
    private val log: (String) -> Unit,
) {
    private val requests = Channel<CompletableDeferred<RefreshResult>>(Channel.UNLIMITED)
    private val _state = MutableStateFlow(RefreshState.NOT_CONNECTED)
    val state: StateFlow<RefreshState> = _state.asStateFlow()

    /**
     * Goes on until the caller ends it together with the connection. Never fails; what goes wrong is only logged. The
     * daily renewal and those of the user all happen here, one after the other, so there are never two at once.
     */
    suspend fun keepFresh(tor: WebRoute) {
        // These were for the last connection, which ended before their turn came.
        generateSequence { requests.tryReceive().getOrNull() }.forEach { it.complete(RefreshResult.FAILED) }
        _state.value = RefreshState.READY
        try {
            // The first websites that the user opens go first.
            var pause = maxOf(millisUntilOld(), HEAD_START_MILLIS)
            while (true) {
                val request = withTimeoutOrNull(pause) { requests.receive() }
                if (request != null && isRecent()) request.complete(RefreshResult.UP_TO_DATE)
                else refresh(tor).let { request?.complete(it) }
                // After a failure the next try comes with the next connection, the next day or when the user asks.
                pause = millisUntilOld().takeIf { it > 0 } ?: REFRESH_EVERY_MILLIS
            }
        } finally {
            _state.value = RefreshState.NOT_CONNECTED
        }
    }

    /** For the user, who does not have to wait for the daily renewal. Fails without a connection, or when it ends. */
    suspend fun refreshNow(): RefreshResult = coroutineScope {
        val answer = CompletableDeferred<RefreshResult>()
        requests.trySend(answer)
        val disconnected = launch { state.first { it == RefreshState.NOT_CONNECTED } }
        select {
            answer.onAwait { it }
            disconnected.onJoin { RefreshResult.FAILED }
        }.also { disconnected.cancel() }
    }

    private suspend fun refresh(tor: WebRoute): RefreshResult {
        _state.value = RefreshState.RUNNING
        var map: String? = null
        var lists = 0
        withTimeoutOrNull(TIME_LIMIT_MILLIS) {
            map = attempt("the map") { tor.get(Moat.MAP_URL).takeIf { CircumventionMap.parse(it) != null } }
            Collector.TRANSPORTS.filter { it.isPluggable }.forEach { if (refreshList(tor, it)) lists++ }
            refreshCountry(tor, map)
            refreshList(tor, Transport.VANILLA) // Last and not counted: Automatic never uses it.
        }
        // Last, because it marks the refresh as done. One that was cut short or got no list starts again.
        map?.takeIf { lists > 0 }?.let { store.saveMap(it) }
        val isDone = isRecent()
        log(if (isDone) "Bridges are up to date" else "Bridges are not up to date")
        _state.value = RefreshState.READY
        return if (isDone) RefreshResult.DONE else RefreshResult.FAILED
    }

    /** Asking again so soon would bring nothing new and only put load on the servers. */
    private fun isRecent(): Boolean = ageMillis() in 0..<RECENT_MILLIS

    private fun millisUntilOld(): Long = ageMillis().let { if (it in 0..<REFRESH_EVERY_MILLIS) REFRESH_EVERY_MILLIS - it else 0 }

    /** Negative if the lists were renewed while the clock was wrong. Then nobody knows how old they are. */
    private fun ageMillis(): Long = System.currentTimeMillis() - (store.renewedAtMillis ?: 0)

    private suspend fun refreshList(tor: WebRoute, transport: Transport): Boolean {
        val lines = Collector.urls(transport).firstNotNullOfOrNull { url ->
            attempt("the ${transport.id} list") { Collector.choose(tor.get(url), transport, Random.Default) }
        }
        if (lines != null) store.saveList(transport, lines)
        return lines != null
    }

    /** Only where Tor is likely to be blocked, because the bridges of this service are scarce. */
    private suspend fun refreshCountry(tor: WebRoute, map: String?) {
        val country = country() ?: return
        val isListed = map?.let(CircumventionMap::parse)?.get(country) != null
        if (!isListed && riskOf(country) == Risk.UNKNOWN) return
        attempt("bridges for the country") { store.saveFromTor(country, tor.askForBridges(country).lines) }
    }

    private suspend fun WebRoute.get(url: String): String =
        fetch(Request.Builder().url(url).build(), MAX_ANSWER_BYTES).text

    /** Null if it failed or took too long. */
    private suspend fun <T : Any> attempt(what: String, request: suspend () -> T?): T? = try {
        withTimeoutOrNull(REQUEST_LIMIT_MILLIS) { request() }
    } catch (e: Exception) {
        currentCoroutineContext().ensureActive()
        log("Updating $what failed: ${e.javaClass.simpleName}")
        null
    }

    private companion object {
        const val REFRESH_EVERY_MILLIS = 24 * 60 * 60 * 1_000L
        const val RECENT_MILLIS = 60 * 60 * 1_000L
        const val HEAD_START_MILLIS = 30_000L
        const val REQUEST_LIMIT_MILLIS = 60_000L
        const val TIME_LIMIT_MILLIS = 120_000L
        const val MAX_ANSWER_BYTES = 256 * 1024L
    }
}
