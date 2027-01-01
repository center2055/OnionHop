package io.github.center2055.onionhop.ui.home

import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.slideInVertically
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.style.TextAlign
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.ui.components.QuietButton
import io.github.center2055.onionhop.ui.theme.Spacing
import io.github.center2055.onionhop.ui.theme.withEvenDigits
import kotlinx.coroutines.delay

/** An attempt that takes longer than this is explained. */
private const val SLOW_AFTER_MILLIS = 20_000L

/**
 * The state in words, and what else there is to know. Only where it [isRoomy] is there a place for everything about
 * the traffic. Otherwise the speeds stand where the time would be, and the rest is in the sheet with the route.
 */
@Composable
internal fun HomeStatus(
    ui: HomeUi,
    traffic: () -> TrafficNow,
    isRoomy: Boolean,
    onDisconnect: () -> Unit,
    onCopied: () -> Unit = {},
) = Column(
    Modifier
        .widthIn(max = ColumnWidth)
        .fillMaxWidth()
        .padding(horizontal = Spacing.textMargin)
        .padding(top = Spacing.m, bottom = Spacing.l),
    verticalArrangement = Arrangement.spacedBy(Spacing.m),
    horizontalAlignment = Alignment.CenterHorizontally,
) {
    Column(verticalArrangement = Arrangement.spacedBy(Spacing.xs), horizontalAlignment = Alignment.CenterHorizontally) {
        StateInWords(
            stringResource(ui.title), ui.sentence?.read().orEmpty(), ui.percent?.let { percentText(it) },
            minLines = if (ui.connectedSince == null) 2 else 1,
        )
        ui.connectedSince?.let {
            if (isRoomy) QuietText(connectedFor(it)) else CurrentTraffic(traffic, withTotals = false)
        }
    }
    if (ui.connectedSince != null && isRoomy) CurrentTraffic(traffic, withTotals = true)
    ui.proxy?.let { ProxyCard(it, onCopied) }
    if (ui.offersDisconnect) {
        QuietButton(stringResource(R.string.home_disconnect), onDisconnect, Modifier.fillMaxWidth())
    }
    Notes(ui.notes, isSlow = isSlow(ui.attempt))
}

/** Reads the numbers by itself, because they change every second. */
@Composable
private fun CurrentTraffic(traffic: () -> TrafficNow, withTotals: Boolean) = TrafficLine(traffic(), withTotals)

/**
 * Screen readers announce every change of [title] and [sentence], but not of [percent]. The sentence takes
 * [minLines], so that the button keeps its size.
 */
@Composable
private fun StateInWords(title: String, sentence: String, percent: String?, minLines: Int) {
    val spoken = listOf(title, sentence).filter(String::isNotEmpty).joinToString("\n")
    Column(
        Modifier.fillMaxWidth().clearAndSetSemantics {
            heading()
            liveRegion = LiveRegionMode.Polite
            contentDescription = spoken
        },
        verticalArrangement = Arrangement.spacedBy(Spacing.xs),
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        val rise = with(LocalDensity.current) { Spacing.s.roundToPx() }
        AnimatedContent(
            title,
            transitionSpec = {
                val enter = fadeIn(tween(180, delayMillis = 60)) +
                    slideInVertically(tween(180, delayMillis = 60)) { rise }
                enter togetherWith fadeOut(tween(90))
            },
            contentAlignment = Alignment.Center,
            label = "state",
        ) { Text(it, textAlign = TextAlign.Center, style = MaterialTheme.typography.headlineLarge) }
        QuietText(
            if (percent == null) sentence else stringResource(R.string.home_progress, sentence, percent),
            style = MaterialTheme.typography.bodyMedium.withEvenDigits,
            minLines = minLines,
        )
    }
}

@Composable
private fun Notes(notes: List<HomeText>, isSlow: Boolean) = Column(
    Modifier.semantics { liveRegion = LiveRegionMode.Polite },
    verticalArrangement = Arrangement.spacedBy(Spacing.s),
    horizontalAlignment = Alignment.CenterHorizontally,
) {
    if (isSlow) QuietText(stringResource(R.string.home_slow))
    notes.forEach { QuietText(it.read()) }
}

@Composable
private fun QuietText(text: String, style: TextStyle = MaterialTheme.typography.bodyMedium, minLines: Int = 1) = Text(
    text,
    color = MaterialTheme.colorScheme.onSurfaceVariant,
    textAlign = TextAlign.Center,
    style = style,
    minLines = minLines,
)

@Composable
private fun isSlow(attempt: Int?): Boolean {
    var isSlow by remember(attempt) { mutableStateOf(false) }
    LaunchedEffect(attempt) {
        if (attempt != null) {
            delay(SLOW_AFTER_MILLIS)
            isSlow = true
        }
    }
    return isSlow
}
