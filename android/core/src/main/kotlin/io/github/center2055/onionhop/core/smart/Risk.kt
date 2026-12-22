package io.github.center2055.onionhop.core.smart

import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.core.Transport.MEEK
import io.github.center2055.onionhop.core.Transport.OBFS4
import io.github.center2055.onionhop.core.Transport.SNOWFLAKE
import io.github.center2055.onionhop.core.Transport.WEBTUNNEL

/** How hard a country makes it to reach Tor. Declared from the mildest to the worst, so the values can be compared. */
enum class Risk { UNKNOWN, MODERATE, RESTRICTED, SEVERE }

private class CountryGroup(val risk: Risk, val order: List<Transport>, vararg val countries: String)

/** Built in, because live measurements rate Iran, Russia and China as open. */
private val COUNTRY_GROUPS = listOf(
    CountryGroup(Risk.SEVERE, listOf(WEBTUNNEL, SNOWFLAKE, OBFS4), "IR", "CN"),
    CountryGroup(Risk.SEVERE, listOf(SNOWFLAKE, OBFS4, MEEK, WEBTUNNEL), "TM"),
    CountryGroup(Risk.RESTRICTED, listOf(SNOWFLAKE, WEBTUNNEL, OBFS4), "RU", "BY"),
    CountryGroup(Risk.RESTRICTED, listOf(WEBTUNNEL, OBFS4, SNOWFLAKE), "MM"),
    CountryGroup(Risk.RESTRICTED, listOf(WEBTUNNEL, SNOWFLAKE, OBFS4), "AZ", "AE", "SY", "KZ", "UZ", "TJ"),
    CountryGroup(Risk.RESTRICTED, listOf(OBFS4, SNOWFLAKE, WEBTUNNEL), "EG", "SA", "VN", "ET", "CU"),
    CountryGroup(
        Risk.MODERATE, listOf(OBFS4, SNOWFLAKE, WEBTUNNEL),
        "HK", "PK", "TR", "IN", "ID", "BD", "QA", "BH", "OM", "JO", "KW", "IQ", "VE",
    ),
)

private val GROUP_BY_COUNTRY = COUNTRY_GROUPS.flatMap { group -> group.countries.map { it to group } }.toMap()

/** The built-in risk of a country given by its upper-case ISO code. */
fun riskOf(country: String?): Risk = GROUP_BY_COUNTRY[country]?.risk ?: Risk.UNKNOWN

/** The built-in order of bridge transports for [country]; empty for a country without a profile. */
internal fun builtInOrder(country: String?): List<Transport> = GROUP_BY_COUNTRY[country]?.order.orEmpty()
