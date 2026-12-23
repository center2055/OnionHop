package io.github.center2055.onionhop.ui.home

import android.icu.text.MeasureFormat
import android.icu.text.NumberFormat
import android.icu.util.Measure
import android.icu.util.MeasureUnit
import android.text.BidiFormatter
import android.text.TextDirectionHeuristics
import android.text.TextUtils
import android.view.View
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import io.github.center2055.onionhop.textLocale
import java.util.Locale

/** An amount of data with as few digits as it takes to see how much it is. */
internal data class DataSize(val value: Double, val unit: Unit, val decimals: Int) {
    enum class Unit { KILOBYTE, MEGABYTE, GIGABYTE }
}

/** Never in single bytes: nobody needs them, and in some languages their name is long. A little is not nothing. */
internal fun dataSizeOf(bytes: Long): DataSize {
    var value = bytes / 1_000.0
    var unit = DataSize.Unit.KILOBYTE
    // From here on it would be rounded to 1000.
    while (value >= 999.5 && unit != DataSize.Unit.entries.last()) {
        value /= 1_000
        unit = DataSize.Unit.entries[unit.ordinal + 1]
    }
    return when {
        bytes == 0L -> DataSize(0.0, unit, 0)
        value < 9.95 -> DataSize(value.coerceAtLeast(0.1), unit, 1)
        else -> DataSize(value, unit, 0)
    }
}

/** Such as "1.2 MB", in the language of the texts around it. */
@Composable
internal fun dataSizeText(bytes: Long): String {
    val locale = textLocale()
    val size = dataSizeOf(bytes)
    return remember(size, locale) { size.format(locale) }
}

private fun DataSize.format(locale: Locale): String {
    val number = NumberFormat.getInstance(locale).apply {
        minimumFractionDigits = decimals
        maximumFractionDigits = decimals
    }
    val unit = when (unit) {
        DataSize.Unit.KILOBYTE -> MeasureUnit.KILOBYTE
        DataSize.Unit.MEGABYTE -> MeasureUnit.MEGABYTE
        DataSize.Unit.GIGABYTE -> MeasureUnit.GIGABYTE
    }
    // The short Arabic units are whole words in newer versions of Android. In other languages narrow has no space.
    val width = if (locale.language == "ar") MeasureFormat.FormatWidth.NARROW else MeasureFormat.FormatWidth.SHORT
    val text = MeasureFormat.getInstance(locale, width, number).format(Measure(value, unit))
    // By itself it would go by the unit, which has Latin letters in Persian, and tear it away from "per second".
    val isRightToLeft = TextUtils.getLayoutDirectionFromLocale(locale) == View.LAYOUT_DIRECTION_RTL
    val direction = if (isRightToLeft) TextDirectionHeuristics.RTL else TextDirectionHeuristics.LTR
    return BidiFormatter.getInstance(locale).unicodeWrap(text, direction)
}
