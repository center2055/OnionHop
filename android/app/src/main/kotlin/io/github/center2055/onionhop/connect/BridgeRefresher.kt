package io.github.center2055.onionhop.connect

import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.core.map.CircumventionMap
import io.github.center2055.onionhop.core.map.Collector
import io.github.center2055.onionhop.core.map.Moat
import io.github.center2055.onionhop.core.smart.Risk
import io.github.center2055.onionhop.core.smart.riskOf
import io.github.center2055.onionhop.net.WebRoute
import kotlin.random.Random
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.delay
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.withTimeoutOrNull
import okhttp3.Request

/**
 * Gets newer bridges through the running Tor once a day, so that the next connect does not depend on the ones that
 * came with the app. [country] is where the user is, as an upper-case code.
 */
internal class BridgeRefresher(
    private val store: BridgeStore,
    private val country: suspend () -> String?,
    private val log: (String) -> Unit,
) {
    /** Never fails; what goes wrong is only logged. */
    suspend fun refreshIfOld(tor: WebRoute) {
        if (System.currentTimeMillis() - store.refreshedAtMillis in 0..<REFRESH_EVERY_MILLIS) return
        delay(HEAD_START_MILLIS)

        var map: String? = null
        withTimeoutOrNull(TIME_LIMIT_MILLIS) {
            map = attempt("the map") { tor.get(Moat.MAP_URL).takeIf { CircumventionMap.parse(it) != null } }
            Collector.TRANSPORTS.forEach { refreshList(tor, it) }
            refreshCountry(tor, map)
        }
        // Last, because it marks the refresh as done. One that was cut short starts again after the next connect.
        map?.let { store.saveMap(it) }
        log(if (map == null) "Bridges are not up to date" else "Bridges are up to date")
    }

    private suspend fun refreshList(tor: WebRoute, transport: Transport) {
        val lines = Collector.urls(transport).firstNotNullOfOrNull { url ->
            attempt("the ${transport.id} list") { Collector.choose(tor.get(url), transport, Random.Default) }
        }
        if (lines != null) store.saveList(transport, lines)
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

        /** The first websites that the user opens go first. */
        const val HEAD_START_MILLIS = 30_000L
        const val REQUEST_LIMIT_MILLIS = 60_000L
        const val TIME_LIMIT_MILLIS = 120_000L
        const val MAX_ANSWER_BYTES = 256 * 1024L
    }
}
