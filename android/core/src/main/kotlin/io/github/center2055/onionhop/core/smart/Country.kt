package io.github.center2055.onionhop.core.smart

/** Where a country came from, in the order in which the sources are trusted. */
enum class CountrySource { SETTING, NETWORK, SIM, REMEMBERED, TIME_ZONE }

/** The country Smart Connect plans for. [code] is an upper-case ISO 3166 code. */
data class CountryChoice(val code: String, val source: CountrySource)

/**
 * Everything the phone knows about its country without asking anybody. Codes may have any case; empty means unknown.
 *
 * [onRoamingMobileData] is true only if mobile data is the network in use and it is roaming. Such traffic usually
 * leaves through the home operator, so only then does the SIM's country say something.
 */
data class CountrySignals(
    val setting: String? = null,
    val network: String? = null,
    val sim: String? = null,
    val onRoamingMobileData: Boolean = false,
    val remembered: String? = null,
    val timeZoneId: String? = null,
) {
    /** The country worth remembering. A guess must not become the reason for the next guess. */
    val reliable: String? get() = countryCode(setting) ?: countryCode(network)
}

/**
 * The user's setting always wins. If the other sources disagree, the most censored country does: a wrong "censored"
 * costs a slower connection, a wrong "open" shows the provider that Tor is being used.
 */
fun chooseCountry(signals: CountrySignals): CountryChoice? {
    countryCode(signals.setting)?.let { return CountryChoice(it, CountrySource.SETTING) }
    return listOfNotNull(
        choice(signals.network, CountrySource.NETWORK),
        choice(signals.sim.takeIf { signals.onRoamingMobileData }, CountrySource.SIM),
        choice(signals.remembered, CountrySource.REMEMBERED),
        choice(countryOfTimeZone(signals.timeZoneId), CountrySource.TIME_ZONE),
    ).maxByOrNull { riskOf(it.code) }
}

private fun choice(code: String?, source: CountrySource) = countryCode(code)?.let { CountryChoice(it, source) }

/** [raw] as an upper-case two-letter code, or null if it is not one. */
internal fun countryCode(raw: String?): String? =
    raw?.trim()?.uppercase()?.takeIf { code -> code.length == 2 && code.all { it in 'A'..'Z' } }
