package io.github.center2055.onionhop.ui.home

import android.icu.text.NumberFormat
import android.text.BidiFormatter
import android.text.TextDirectionHeuristics
import android.text.TextUtils
import android.view.View
import androidx.annotation.StringRes
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.res.stringResource
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.textLocale
import java.util.Locale

/** An amount of data with as few digits as it takes to see how much it is. */
internal data class DataSize(val value: Double, val unit: Unit, val decimals: Int) {
    /** Our own names, because those of Android are whole words in some versions, which take too much room. */
    enum class Unit(@StringRes val text: Int) {
        KILOBYTE(R.string.home_data_kilobytes),
        MEGABYTE(R.string.home_data_megabytes),
        GIGABYTE(R.string.home_data_gigabytes),
    }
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
    val number = remember(size, locale) {
        NumberFormat.getInstance(locale).apply {
            minimumFractionDigits = size.decimals
            maximumFractionDigits = size.decimals
        }.format(size.value)
    }
    return stringResource(size.unit.text, number).inDirectionOf(locale)
}

/** By itself it would go by the unit, which has Latin letters in Persian, and tear it away from "per second". */
private fun String.inDirectionOf(locale: Locale): String {
    val isRightToLeft = TextUtils.getLayoutDirectionFromLocale(locale) == View.LAYOUT_DIRECTION_RTL
    val direction = if (isRightToLeft) TextDirectionHeuristics.RTL else TextDirectionHeuristics.LTR
    return BidiFormatter.getInstance(locale).unicodeWrap(this, direction)
}
