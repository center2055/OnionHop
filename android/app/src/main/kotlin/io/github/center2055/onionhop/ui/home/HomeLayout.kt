package io.github.center2055.onionhop.ui.home

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawing
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.coerceAtMost
import androidx.compose.ui.unit.coerceIn
import androidx.compose.ui.unit.dp
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.ui.theme.Spacing

internal enum class HomeLayout {
    /** Everything in one column. */
    COLUMN,

    /** A phone on its side: the bulb on the left, everything else beside it. */
    LOW,

    /** A tablet: the bulb with the button on the left, the rows on the right. */
    WIDE,
}

/** Longer lines and wider buttons are harder to use. */
internal val ColumnWidth = 480.dp
private const val LARGE_TEXT = 1.5f

/** [width] and [height] are what the system bars and the navigation leave over. */
internal fun homeLayout(width: Dp, height: Dp): HomeLayout = when {
    height < 440.dp && width >= 560.dp -> HomeLayout.LOW
    width >= 720.dp -> HomeLayout.WIDE
    else -> HomeLayout.COLUMN
}

/** The bulb gives way to the text: to a large font, and in low windows. */
internal fun bulbHeight(layout: HomeLayout, height: Dp, fontScale: Float): Dp {
    val fitting = when (layout) {
        HomeLayout.COLUMN -> (height * 0.36f).coerceIn(140.dp, 300.dp)
        HomeLayout.LOW -> (height - Spacing.xxl).coerceIn(140.dp, 244.dp)
        HomeLayout.WIDE -> (height * 0.42f).coerceIn(140.dp, 320.dp)
    }
    return if (fontScale >= LARGE_TEXT) fitting.coerceAtMost(160.dp) else fitting
}

/** Puts the three parts of Home where the window has room for them. */
@Composable
internal fun HomeFrame(
    bulb: @Composable (Modifier) -> Unit,
    status: @Composable () -> Unit,
    rows: @Composable () -> Unit,
    snackbar: @Composable (Modifier) -> Unit,
) = Surface(Modifier.fillMaxSize(), color = MaterialTheme.colorScheme.background) {
    BoxWithConstraints(Modifier.windowInsetsPadding(WindowInsets.safeDrawing)) {
        val layout = homeLayout(maxWidth, maxHeight)
        val bulbSize = Modifier.height(bulbHeight(layout, maxHeight, LocalDensity.current.fontScale))
        when (layout) {
            HomeLayout.COLUMN -> ScrollingColumn(Modifier.fillMaxSize()) {
                AppName()
                bulb(bulbSize)
                status()
                rows()
            }
            HomeLayout.LOW -> TwoColumns(
                start = { bulb(bulbSize) },
                end = {
                    status()
                    rows()
                },
            )
            HomeLayout.WIDE -> Column {
                AppName()
                TwoColumns(
                    start = {
                        bulb(bulbSize)
                        status()
                    },
                    end = rows,
                )
            }
        }
        snackbar(Modifier.align(Alignment.BottomCenter))
    }
}

@Composable
private fun AppName() = Text(
    stringResource(R.string.app_name),
    Modifier.fillMaxWidth().padding(horizontal = Spacing.textMargin, vertical = Spacing.m),
    style = MaterialTheme.typography.titleLarge,
)

@Composable
private fun TwoColumns(start: @Composable () -> Unit, end: @Composable () -> Unit) = Row(
    Modifier.fillMaxSize().padding(horizontal = Spacing.s),
    horizontalArrangement = Arrangement.spacedBy(Spacing.l, Alignment.CenterHorizontally),
    verticalAlignment = Alignment.CenterVertically,
) {
    ScrollingColumn(Modifier.weight(1f, fill = false), start)
    ScrollingColumn(Modifier.weight(1f, fill = false), end)
}

@Composable
private fun ScrollingColumn(modifier: Modifier, content: @Composable () -> Unit) = Column(
    modifier.verticalScroll(rememberScrollState()).padding(bottom = Spacing.xl),
    horizontalAlignment = Alignment.CenterHorizontally,
) { content() }
