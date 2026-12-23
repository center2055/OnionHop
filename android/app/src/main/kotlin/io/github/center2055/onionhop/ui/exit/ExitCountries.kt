package io.github.center2055.onionhop.ui.exit

import android.content.res.AssetManager
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json

/**
 * How many exits each country has, by its code in lowercase. The file is a copy of the desktop app's
 * `tor-countries.json`; copy it again before a release.
 */
internal suspend fun loadExitCountries(assets: AssetManager): Map<String, Int> = withContext(Dispatchers.IO) {
    parseExitCountries(assets.open("exit-countries.json").use { it.readBytes().decodeToString() })
}

internal fun parseExitCountries(json: String): Map<String, Int> = lenientJson.decodeFromString<ExitListDto>(json).countries
    .filter { it.exits > 0 && it.code !in NOT_A_COUNTRY }
    .associate { it.code to it.exits }

/** With so few, one busy exit is enough to make everything slow. */
internal const val FEW_EXITS = 5

/** Addresses that belong to the European Union as a whole. */
private val NOT_A_COUNTRY = setOf("eu")

private val lenientJson = Json { ignoreUnknownKeys = true }

@Serializable
private class ExitListDto(@SerialName("Countries") val countries: List<ExitCountryDto>)

@Serializable
private class ExitCountryDto(@SerialName("CountryCode") val code: String, @SerialName("ExitNodes") val exits: Int)
