package io.github.center2055.onionhop.core.smart

import io.github.center2055.onionhop.core.Transport
import kotlinx.serialization.Serializable
import kotlinx.serialization.SerializationException
import kotlinx.serialization.json.Json
import kotlin.time.Duration
import kotlin.time.Duration.Companion.days
import kotlin.time.Duration.Companion.hours

private val WINNER_LIFETIME = 14.days
private val FAILURE_LIFETIME = 48.hours
private val COUNTRY_LIFETIME = 30.days
private const val MAX_WINNERS = 64
private const val MAX_FAILURES = 256

private val JSON = Json { ignoreUnknownKeys = true }

/**
 * What worked and what failed on which network, and the last country known for sure. Immutable: every change returns
 * a new memory. A network is an opaque key; null means the network is unknown, and nothing is remembered for it.
 */
@Serializable
data class NetworkMemory(
    private val winners: List<Entry> = emptyList(),
    private val failures: List<Entry> = emptyList(),
    private val country: Country? = null,
) {
    @Serializable
    data class Entry(val network: String, val transport: Transport, val atMillis: Long)

    @Serializable
    data class Country(val code: String, val atMillis: Long)

    fun winner(network: String?, nowMillis: Long): Transport? =
        winners.lastOrNull { it.network == network && isFresh(it.atMillis, nowMillis, WINNER_LIFETIME) }?.transport

    fun failed(network: String?, nowMillis: Long): Set<Transport> = failures
        .filter { it.network == network && isFresh(it.atMillis, nowMillis, FAILURE_LIFETIME) }
        .mapTo(mutableSetOf()) { it.transport }

    fun country(nowMillis: Long): String? =
        country?.takeIf { isFresh(it.atMillis, nowMillis, COUNTRY_LIFETIME) }?.code

    fun withSuccess(network: String?, transport: Transport, nowMillis: Long): NetworkMemory {
        if (network == null) return this
        return copy(
            winners = (winners.filterNot { it.network == network } + Entry(network, transport, nowMillis))
                .takeLast(MAX_WINNERS),
            failures = failures.without(network, transport),
        )
    }

    /** Also forgets the winner if it is the one that failed, or it would lead again next time (#98). */
    fun withFailure(network: String?, transport: Transport, nowMillis: Long): NetworkMemory {
        if (network == null) return this
        return copy(
            winners = winners.without(network, transport),
            failures = (failures.without(network, transport) + Entry(network, transport, nowMillis))
                .takeLast(MAX_FAILURES),
        )
    }

    /** Give it [CountrySignals.reliable] only, never the country of a Tor exit. */
    fun withCountry(code: String?, nowMillis: Long): NetworkMemory =
        countryCode(code)?.let { copy(country = Country(it, nowMillis)) } ?: this

    fun toJson(): String = JSON.encodeToString(this)

    companion object {
        /** Reads what [toJson] wrote. A damaged file means an empty memory, never an error. */
        fun fromJson(text: String): NetworkMemory = try {
            JSON.decodeFromString(text)
        } catch (_: SerializationException) {
            NetworkMemory()
        }
    }
}

private fun List<NetworkMemory.Entry>.without(network: String, transport: Transport) =
    filterNot { it.network == network && it.transport == transport }

/** An entry from the future was written while the clock was wrong. It would never expire, so it does not count. */
private fun isFresh(atMillis: Long, nowMillis: Long, lifetime: Duration): Boolean =
    nowMillis - atMillis in 0..lifetime.inWholeMilliseconds
