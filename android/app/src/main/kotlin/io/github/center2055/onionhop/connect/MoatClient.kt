package io.github.center2055.onionhop.connect

import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.core.map.Moat
import io.github.center2055.onionhop.core.map.MoatAnswer
import io.github.center2055.onionhop.core.smart.clockError
import io.github.center2055.onionhop.net.WebRoute
import io.github.center2055.onionhop.net.WebText
import java.io.IOException
import kotlinx.coroutines.withTimeoutOrNull
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody

/** What Tor's bridge service said. */
sealed interface BridgeAnswer {
    /**
     * [lines] is empty if Tor has none to give. [clockIsWrong]: this phone's clock is so far off that many bridges
     * refuse to talk to it.
     */
    data class Received(val lines: List<BridgeLine>, val clockIsWrong: Boolean = false) : BridgeAnswer

    data object Unreachable : BridgeAnswer
}

/** Runs a request over meek, see [io.github.center2055.onionhop.engine.LyrebirdTransport.withMeek]. */
internal typealias OverMeek = suspend (request: suspend (WebRoute) -> BridgeAnswer) -> BridgeAnswer

/**
 * Asks Tor's bridge service for bridges while Tor cannot connect. The request goes through meek, never over the plain
 * network, so to the provider it looks like a visit to a large website. That is no new risk in any country: Snowflake
 * is part of every ladder and starts with the same websites.
 */
internal class MoatClient(
    private val store: BridgeStore,
    private val log: (String) -> Unit,
    private val overMeek: OverMeek,
) {
    /** [country] is an upper-case code, or null if it is unknown. The bridges are kept for the next connect. */
    suspend fun askForBridges(country: String?): BridgeAnswer {
        val answer = try {
            withTimeoutOrNull(TIME_LIMIT_MILLIS) { overMeek { it.askForBridges(country) } }
        } catch (e: IOException) {
            log("Asking for bridges failed: ${e.javaClass.simpleName}")
            null
        }
        if (answer !is BridgeAnswer.Received) {
            log("Tor's bridge service did not answer")
            return BridgeAnswer.Unreachable
        }
        log("Tor's bridge service sent ${answer.lines.size} bridges")
        store.saveFromTor(country, answer.lines)
        return answer
    }

    private companion object {
        const val TIME_LIMIT_MILLIS = 20_000L
    }
}

/** Asks Tor's bridge service on any route. Fails with [IOException] if there is no answer. */
internal suspend fun WebRoute.askForBridges(country: String?): BridgeAnswer.Received {
    // Without a country the service would guess one from the address it sees, which is not the user's.
    val forCountry = country?.let { post(Moat.SETTINGS_URL, Moat.requestBody(it)) }
    val answer = forCountry?.takeIf { Moat.parseAnswer(it.text) is MoatAnswer.Bridges }
        ?: post(Moat.DEFAULTS_URL, Moat.requestBody(country = null))
    val bridges = (Moat.parseAnswer(answer.text) as? MoatAnswer.Bridges)?.bridges
    val clockError = clockError(answer.date, answer.age, System.currentTimeMillis())
    return BridgeAnswer.Received(bridges?.lines.orEmpty(), clockIsWrong = clockError != null)
}

private suspend fun WebRoute.post(url: String, body: String): WebText = fetch(
    // As bytes, because OkHttp adds a charset to the type of a text.
    Request.Builder().url(url).post(body.encodeToByteArray().toRequestBody(Moat.CONTENT_TYPE.toMediaType())).build(),
    MAX_ANSWER_BYTES,
)

private const val MAX_ANSWER_BYTES = 64 * 1024L
