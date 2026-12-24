package io.github.center2055.onionhop

import android.content.Context
import androidx.annotation.StringRes
import io.github.center2055.onionhop.core.Transport
import java.util.IllformedLocaleException
import java.util.Locale

/** The name of a way into Tor. */
@get:StringRes
val Transport.label: Int
    get() = when (this) {
        Transport.DIRECT -> R.string.transport_direct
        Transport.OBFS4 -> R.string.transport_obfs4
        Transport.WEBTUNNEL -> R.string.transport_webtunnel
        Transport.SNOWFLAKE -> R.string.transport_snowflake
        Transport.MEEK -> R.string.transport_meek
        Transport.VANILLA -> R.string.transport_vanilla
    }

/** The name of the country with this two-letter [code], in the language of [locale]. */
fun countryName(code: String, locale: Locale): String = try {
    Locale.Builder().setRegion(code).build().getDisplayCountry(locale)
} catch (_: IllformedLocaleException) {
    code
}

/** The same in the language of the texts. */
fun Context.countryName(code: String): String = countryName(code, textLocale())
