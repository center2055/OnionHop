package io.github.center2055.onionhop.ui.home

import android.icu.text.MeasureFormat
import android.icu.util.Measure
import android.icu.util.MeasureUnit
import android.os.SystemClock
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.produceState
import androidx.compose.ui.res.stringResource
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.repeatOnLifecycle
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.textLocale
import java.util.Locale
import kotlinx.coroutines.delay

private const val MINUTE_MILLIS = 60_000L

/** Such as "Connected for 1 hour, 12 minutes". [since] is a time of [SystemClock.elapsedRealtime]. */
@Composable
internal fun connectedFor(since: Long): String {
    val lifecycle = LocalLifecycleOwner.current.lifecycle
    val minutes by produceState(minutesSince(since), since) {
        lifecycle.repeatOnLifecycle(Lifecycle.State.STARTED) {
            while (true) {
                value = minutesSince(since)
                delay(MINUTE_MILLIS - (SystemClock.elapsedRealtime() - since) % MINUTE_MILLIS)
            }
        }
    }
    if (minutes == 0L) return stringResource(R.string.home_connected_now)
    return stringResource(R.string.home_connected_for, durationText(minutes, textLocale()))
}

private fun minutesSince(since: Long): Long = (SystemClock.elapsedRealtime() - since) / MINUTE_MILLIS

private fun durationText(minutes: Long, locale: Locale): String {
    val parts = listOf(Measure(minutes / 60, MeasureUnit.HOUR), Measure(minutes % 60, MeasureUnit.MINUTE))
    return MeasureFormat.getInstance(locale, MeasureFormat.FormatWidth.WIDE)
        .formatMeasures(*parts.filter { it.number.toLong() > 0 }.toTypedArray())
}
