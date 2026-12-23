package io.github.center2055.onionhop.ui.home

import android.content.res.Configuration
import android.text.format.Formatter
import androidx.annotation.StringRes
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.rotate
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.unit.sp
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.textLocale
import io.github.center2055.onionhop.ui.theme.OnionHopTheme
import io.github.center2055.onionhop.ui.theme.Spacing
import io.github.center2055.onionhop.ui.theme.withEvenDigits
import io.github.center2055.onionhop.vpn.Traffic

private val ARROW = 18.sp

/** Enough for most speeds, so that the two halves stay where they are while the numbers change. */
private val NUMBER_WIDTH = 72.sp

/** How fast the apps receive and send, and below that how much it was [withTotals]. */
@Composable
internal fun TrafficLine(traffic: TrafficNow, withTotals: Boolean) = FlowRow(
    horizontalArrangement = Arrangement.spacedBy(Spacing.xl, Alignment.CenterHorizontally),
    verticalArrangement = Arrangement.spacedBy(Spacing.xs),
) {
    val (perSecond, total) = traffic
    Direction(R.string.home_traffic_received, 0f, perSecond.received, total.received, withTotals)
    Direction(R.string.home_traffic_sent, 180f, perSecond.sent, total.sent, withTotals)
}

/** An arrow that points down, turned by [degrees], and the numbers beside it. [spoken] is for screen readers. */
@Composable
private fun Direction(@StringRes spoken: Int, degrees: Float, perSecond: Long, total: Long, withTotals: Boolean) {
    val speedText = stringResource(R.string.home_traffic_speed, dataSize(perSecond))
    val totalText = dataSize(total)
    val description = stringResource(spoken, speedText, totalText)
    val density = LocalDensity.current
    val typography = MaterialTheme.typography
    Row(
        Modifier.clearAndSetSemantics { contentDescription = description },
        horizontalArrangement = Arrangement.spacedBy(Spacing.s),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Icon(
            painterResource(R.drawable.ic_arrow_down),
            contentDescription = null,
            Modifier.size(with(density) { ARROW.toDp() }).rotate(degrees),
            tint = OnionHopTheme.colors.sprout,
        )
        Column(Modifier.widthIn(min = with(density) { NUMBER_WIDTH.toDp() })) {
            Text(
                speedText,
                color = MaterialTheme.colorScheme.onBackground,
                softWrap = false,
                style = (if (withTotals) typography.titleMedium else typography.bodyMedium).withEvenDigits,
            )
            if (withTotals) {
                Text(
                    totalText,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                    softWrap = false,
                    style = typography.labelLarge.withEvenDigits,
                )
            }
        }
    }
}

/** Such as "32.8 MB received, 2.1 MB sent". */
@Composable
internal fun trafficText(total: Traffic): String =
    stringResource(R.string.home_traffic_total, dataSize(total.received), dataSize(total.sent))

/** Such as "1.2 MB", in the language of the texts around it. */
@Composable
private fun dataSize(bytes: Long): String {
    val context = LocalContext.current
    val current = LocalConfiguration.current
    val locale = textLocale()
    val localized = remember(context, current, locale) {
        context.createConfigurationContext(Configuration(current).apply { setLocale(locale) })
    }
    return Formatter.formatShortFileSize(localized, bytes)
}
