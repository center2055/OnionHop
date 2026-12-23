package io.github.center2055.onionhop.core.map

import kotlinx.serialization.Serializable
import kotlinx.serialization.json.add
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put
import kotlinx.serialization.json.putJsonArray

/** Tor's service that hands out bridges. Only the messages are here, the request itself is up to the app. */
object Moat {
    private const val CIRCUMVENTION = "https://bridges.torproject.org/moat/circumvention"

    /** POST a [requestBody] with [CONTENT_TYPE]. */
    const val SETTINGS_URL = "$CIRCUMVENTION/settings"

    /** Same request without a country, for countries without special settings. */
    const val DEFAULTS_URL = "$CIRCUMVENTION/defaults"

    /** GET, see [CircumventionMap.parse]. */
    const val MAP_URL = "$CIRCUMVENTION/map"

    /**
     * How the meek transport reaches the service: "url|front+front". The server behind the url only passes bytes on,
     * so TLS and its certificate check are between the app and the service itself.
     */
    const val MEEK_TARGETS = "https://1723079976.rsc.cdn77.org|www.cdn77.com+www.phpmyadmin.net+app.datapacket.com"

    const val CONTENT_TYPE = "application/vnd.api+json"

    private val REQUESTED = listOf("webtunnel", "snowflake", "obfs4")

    /** Without a [country] the server takes the one of the sender, which is wrong as soon as the request goes through Tor. */
    fun requestBody(country: String?): String = buildJsonObject {
        if (country != null) put("country", country.lowercase())
        putJsonArray("transports") { REQUESTED.forEach { add(it) } }
    }.toString()

    fun parseAnswer(json: String): MoatAnswer {
        val answer = decodeOrNull<AnswerDto>(json) ?: return MoatAnswer.Failed(code = null)
        answer.errors?.firstOrNull()?.let { return MoatAnswer.Failed(it.code) }
        val settings = answer.settings ?: return MoatAnswer.Failed(code = null)
        if (settings.isEmpty()) return MoatAnswer.NoSpecialSettings
        return MoatAnswer.Bridges(settings.toCountryBridges())
    }

    @Serializable
    private data class AnswerDto(val settings: List<SettingDto>? = null, val errors: List<ErrorDto>? = null)

    @Serializable
    private data class ErrorDto(val code: Int? = null)
}

sealed interface MoatAnswer {
    data class Bridges(val bridges: CountryBridges) : MoatAnswer

    /** The country needs nothing special. Ask [Moat.DEFAULTS_URL] instead. */
    data object NoSpecialSettings : MoatAnswer

    /** [code] is the error the server names, such as 406 for an unknown country. Null if the answer is unreadable. */
    data class Failed(val code: Int?) : MoatAnswer
}
