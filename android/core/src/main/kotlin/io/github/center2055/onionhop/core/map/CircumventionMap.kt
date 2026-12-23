package io.github.center2055.onionhop.core.map

import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.core.bridge.readBridgeList
import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json

/**
 * What Tor recommends for one country: the transports in the order to try them, each with its lines.
 * A transport often has no lines here. Then they come from the other sources.
 */
data class CountryBridges(val byTransport: Map<Transport, List<BridgeLine>>) {
    val transports: List<Transport> get() = byTransport.keys.toList()
    val lines: List<BridgeLine> get() = byTransport.values.flatten()
}

/** Tor's circumvention map: the countries where a normal connection to Tor does not work well. */
class CircumventionMap private constructor(private val countries: Map<String, CountryBridges>) {
    val countryCodes: Set<String> get() = countries.keys

    /** Null if Tor has no special advice for this two-letter [country]. */
    operator fun get(country: String): CountryBridges? = countries[country.lowercase()]

    companion object {
        /** Reads the map from the assets or from [Moat.MAP_URL], or returns null if it is damaged or empty. */
        fun parse(json: String): CircumventionMap? {
            val countries = decodeOrNull<Map<String, CountryDto>>(json) ?: return null
            val usable = countries.entries
                .associate { (code, country) -> code.lowercase() to country.settings.toCountryBridges() }
                .filterValues { it.byTransport.isNotEmpty() }
            return if (usable.isEmpty()) null else CircumventionMap(usable)
        }
    }
}

@Serializable
private data class CountryDto(val settings: List<SettingDto>? = null)

@Serializable
internal data class SettingDto(val bridges: BridgesDto)

@Serializable
internal data class BridgesDto(
    val type: String,
    @SerialName("bridge_strings") val lines: List<String>? = null,
)

/** Merges entries of the same transport and leaves out transports this app does not have. */
internal fun List<SettingDto>?.toCountryBridges(): CountryBridges {
    val byTransport = LinkedHashMap<Transport, List<BridgeLine>>()
    for ((bridges) in orEmpty()) {
        val transport = transportOfType(bridges.type) ?: continue
        val lines = readBridgeList(bridges.lines.orEmpty().joinToString("\n")).filter { it.transport == transport }
        byTransport[transport] = (byTransport[transport].orEmpty() + lines).distinct()
    }
    return CountryBridges(byTransport)
}

private fun transportOfType(type: String): Transport? = when (type) {
    "webtunnel" -> Transport.WEBTUNNEL
    "snowflake" -> Transport.SNOWFLAKE
    "obfs4" -> Transport.OBFS4
    "meek", "meek-azure" -> Transport.MEEK
    else -> null
}

private val lenientJson = Json { ignoreUnknownKeys = true }

/** The parser throws a SerializationException for bad syntax and a plain IllegalArgumentException for a wrong shape. */
internal inline fun <reified T> decodeOrNull(json: String): T? = try {
    lenientJson.decodeFromString<T>(json)
} catch (_: IllegalArgumentException) {
    null
}
