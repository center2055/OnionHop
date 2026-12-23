package io.github.center2055.onionhop.ui.home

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
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.rememberTextMeasurer
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.sp
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.ui.theme.OnionHopTheme
import io.github.center2055.onionhop.ui.theme.Spacing
import io.github.center2055.onionhop.ui.theme.withEvenDigits
import io.github.center2055.onionhop.vpn.Traffic

private val ARROW = 18.sp

/** Screen readers read a text again when it changes, so what they get changes only this often. */
private const val SPOKEN_MILLIS = 15_000L

/** How fast the apps receive and send, and below that how much it was [withTotals]. */
@Composable
internal fun TrafficLine(traffic: TrafficNow, withTotals: Boolean) {
    val typography = MaterialTheme.typography
    val style = (if (withTotals) typography.titleMedium else typography.bodyMedium).withEvenDigits
    val width = widestSpeed(style)
    val spoken = spoken(traffic)
    FlowRow(
        horizontalArrangement = Arrangement.spacedBy(Spacing.xl, Alignment.CenterHorizontally),
        verticalArrangement = Arrangement.spacedBy(Spacing.xs),
    ) {
        Direction(
            degrees = 0f,
            spokenText(R.string.home_traffic_received, spoken.perSecond.received, spoken.total.received),
            speedText(traffic.perSecond.received),
            dataSizeText(traffic.total.received).takeIf { withTotals },
            style, width,
        )
        Direction(
            degrees = 180f,
            spokenText(R.string.home_traffic_sent, spoken.perSecond.sent, spoken.total.sent),
            speedText(traffic.perSecond.sent),
            dataSizeText(traffic.total.sent).takeIf { withTotals },
            style, width,
        )
    }
}

/** An arrow that points down, turned by [degrees], and the numbers beside it. */
@Composable
private fun Direction(degrees: Float, spoken: String, speed: String, total: String?, style: TextStyle, width: Dp) = Row(
    Modifier.clearAndSetSemantics { contentDescription = spoken },
    horizontalArrangement = Arrangement.spacedBy(Spacing.s),
    verticalAlignment = Alignment.CenterVertically,
) {
    Icon(
        painterResource(R.drawable.ic_arrow_down),
        contentDescription = null,
        Modifier.size(with(LocalDensity.current) { ARROW.toDp() }).rotate(degrees),
        tint = OnionHopTheme.colors.sprout,
    )
    Column(Modifier.widthIn(min = width)) {
        Text(speed, color = MaterialTheme.colorScheme.onBackground, softWrap = false, style = style)
        if (total != null) {
            Text(
                total,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
                softWrap = false,
                style = MaterialTheme.typography.labelLarge.withEvenDigits,
            )
        }
    }
}

@Composable
private fun speedText(perSecond: Long): String = stringResource(R.string.home_traffic_speed, dataSizeText(perSecond))

@Composable
private fun spokenText(@StringRes text: Int, perSecond: Long, total: Long): String =
    stringResource(text, speedText(perSecond), dataSizeText(total))

/** The room for any usual speed, so that nothing moves while the numbers change. */
@Composable
private fun widestSpeed(style: TextStyle): Dp {
    val measurer = rememberTextMeasurer()
    val samples = listOf(speedText(888_000), speedText(8_800_000))
    val pixels = remember(measurer, samples, style) { samples.maxOf { measurer.measure(it, style).size.width } }
    return with(LocalDensity.current) { pixels.toDp() }
}

/** What screen readers get: numbers from a moment ago, unless the apps have just started or stopped. */
@Composable
private fun spoken(traffic: TrafficNow): TrafficNow =
    remember(traffic.atMillis / SPOKEN_MILLIS, traffic.perSecond == Traffic.None) { traffic }

/** Such as "32.8 MB received, 2.1 MB sent". */
@Composable
internal fun TrafficTotal(traffic: TrafficNow) {
    val spoken = totalText(spoken(traffic).total)
    QuietLine(totalText(traffic.total), Modifier.clearAndSetSemantics { contentDescription = spoken })
}

@Composable
private fun totalText(total: Traffic): String =
    stringResource(R.string.home_traffic_total, dataSizeText(total.received), dataSizeText(total.sent))
