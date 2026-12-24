package io.github.center2055.onionhop.ui.home

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.heightIn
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
import androidx.compose.ui.unit.coerceIn
import androidx.compose.ui.unit.dp
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.ui.theme.Spacing

internal enum class HomeLayout {
    /** Everything in one column. */
    COLUMN,

    /** A phone on its side: the button on the left, everything else beside it. */
    LOW,

    /** A tablet: the button with the state on the left, the rows on the right. */
    WIDE,
}

/** Longer lines and wider buttons are harder to use. */
internal val ColumnWidth = 480.dp
internal val ButtonMax = 232.dp
private const val LARGE_TEXT = 1.5f

/** From this height on there is room for more than the usual words, unless the text is large. */
private val ROOMY = 600.dp

/** [width] and [height] are what the system bars and the navigation leave over. */
internal fun homeLayout(width: Dp, height: Dp): HomeLayout = when {
    height < 440.dp && width >= 560.dp -> HomeLayout.LOW
    width >= 720.dp -> HomeLayout.WIDE
    else -> HomeLayout.COLUMN
}

/** The button's size in the layouts with two columns. Where the state stands below it, it gives way to a large font. */
internal fun buttonSize(isLow: Boolean, height: Dp, fontScale: Float): Dp = when {
    isLow -> (height - Spacing.xxl).coerceIn(140.dp, ButtonMax)
    fontScale >= LARGE_TEXT -> (height * 0.5f).coerceIn(140.dp, 220.dp)
    else -> (height * 0.5f).coerceIn(140.dp, ButtonMax)
}

/**
 * Puts the three parts of Home where the window has room for them. [state] is what the button changes its size for. It
 * gets the least height it should have, and [status] whether there is room for more than what is needed.
 */
@Composable
internal fun HomeFrame(
    state: Any,
    button: @Composable (Modifier) -> Unit,
    status: @Composable (isRoomy: Boolean) -> Unit,
    rows: @Composable () -> Unit,
    snackbar: @Composable (Modifier) -> Unit,
) = Surface(Modifier.fillMaxSize(), color = MaterialTheme.colorScheme.background) {
    BoxWithConstraints(Modifier.windowInsetsPadding(WindowInsets.safeDrawing)) {
        val layout = homeLayout(maxWidth, maxHeight)
        val isLow = layout == HomeLayout.LOW
        val size = Modifier.heightIn(min = buttonSize(isLow, maxHeight, LocalDensity.current.fontScale))
        val isRoomy = maxHeight >= ROOMY * LocalDensity.current.fontScale
        when (layout) {
            HomeLayout.COLUMN -> FittingColumn(maxHeight, state, { AppName() }, { button(Modifier) }, { status(isRoomy) }, rows)
            HomeLayout.LOW -> TwoColumns(
                start = { button(size) },
                end = {
                    status(isRoomy)
                    rows()
                },
            )
            HomeLayout.WIDE -> Column {
                AppName()
                TwoColumns(
                    start = {
                        button(size)
                        status(isRoomy)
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
    Modifier.padding(horizontal = Spacing.textMargin, vertical = Spacing.m),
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
