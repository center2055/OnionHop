package io.github.center2055.onionhop.ui.bridge

import android.icu.text.DateFormat
import java.time.Instant
import java.time.ZoneId
import java.util.Date
import java.util.Locale

internal fun isToday(
    atMillis: Long,
    nowMillis: Long = System.currentTimeMillis(),
    zone: ZoneId = ZoneId.systemDefault(),
): Boolean = dayOf(atMillis, zone) == dayOf(nowMillis, zone)

private fun dayOf(millis: Long, zone: ZoneId) = Instant.ofEpochMilli(millis).atZone(zone).toLocalDate()

/** Such as 12/20/26, in the calendar and the digits of the language. */
internal fun shortDate(atMillis: Long, locale: Locale): String =
    DateFormat.getDateInstance(DateFormat.SHORT, locale).format(Date(atMillis))

/** Such as 14:05 or 2:05 PM. */
internal fun shortTime(atMillis: Long, locale: Locale, is24Hour: Boolean): String =
    DateFormat.getInstanceForSkeleton(if (is24Hour) "Hm" else "hm", locale).format(Date(atMillis))
