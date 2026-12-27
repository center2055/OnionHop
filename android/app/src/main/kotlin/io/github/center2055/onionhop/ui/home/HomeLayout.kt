package io.github.center2055.onionhop.ui.home

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxHeight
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
import androidx.compose.ui.layout.Layout
import androidx.compose.ui.layout.Placeable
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
 * Puts the parts of Home where the window has room for them. The [button] gets the least height it should have. It has
 * the place that is right for the [usual] parts, so that it stays where it is while the [shown] ones change. In one
 * column the line with the bridge does the same; beside the button there is too little room for that.
 */
@Composable
internal fun HomeFrame(
    state: Any,
    button: @Composable (Modifier) -> Unit,
    shown: HomeParts,
    usual: HomeParts,
    snackbar: @Composable (Modifier) -> Unit,
) = Surface(Modifier.fillMaxSize(), color = MaterialTheme.colorScheme.background) {
    BoxWithConstraints(Modifier.windowInsetsPadding(WindowInsets.safeDrawing)) {
        val layout = homeLayout(maxWidth, maxHeight)
        val isLow = layout == HomeLayout.LOW
        val size = Modifier.heightIn(min = buttonSize(isLow, maxHeight, LocalDensity.current.fontScale))
        val isRoomy = maxHeight >= ROOMY * LocalDensity.current.fontScale
        when (layout) {
            HomeLayout.COLUMN -> FittingColumn(
                maxHeight, isRoomy, state, { AppName() }, { button(Modifier) }, shown, usual,
                words = { UsualButtons.forEach { OnionButtonRoom(it) } },
            )
            HomeLayout.LOW -> TwoColumns(
                start = { modifier -> ScrollingColumn(modifier) { button(size) } },
                end = {
                    shown.status(isRoomy)
                    shown.rows()
                },
            )
            HomeLayout.WIDE -> Column {
                AppName()
                TwoColumns(
                    start = { modifier ->
                        SteadyColumn(modifier, { button(size) }, { shown.status(isRoomy) }, { usual.status(isRoomy) })
                    },
                    end = shown.rows,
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
private fun TwoColumns(start: @Composable (Modifier) -> Unit, end: @Composable () -> Unit) = Row(
    Modifier.fillMaxSize().padding(horizontal = Spacing.s),
    horizontalArrangement = Arrangement.spacedBy(Spacing.l, Alignment.CenterHorizontally),
    verticalAlignment = Alignment.CenterVertically,
) {
    start(Modifier.weight(1f, fill = false))
    ScrollingColumn(Modifier.weight(1f, fill = false), end)
}

/**
 * The [button] and the [status], where they would be in the middle of the window with the [usual] status. Another one
 * moves the button only if it has no room otherwise.
 */
@Composable
private fun SteadyColumn(
    modifier: Modifier,
    button: @Composable () -> Unit,
    status: @Composable () -> Unit,
    usual: @Composable () -> Unit,
) = Layout(
    contents = listOf(button, status, { Unseen(usual) }),
    // Scrolling keeps the height of the window as the least height.
    modifier.fillMaxHeight().verticalScroll(rememberScrollState()).padding(bottom = Spacing.xl),
) { parts, constraints ->
    val loose = constraints.copy(minWidth = 0, minHeight = 0)
    val (placedButton, placedStatus, usualStatus) = parts.map { part -> part.map { it.measure(loose) } }
    fun List<Placeable>.height() = maxOfOrNull { it.height } ?: 0

    val height = placedButton.height() + placedStatus.height()
    val top = ((constraints.minHeight - placedButton.height() - usualStatus.height()) / 2)
        .coerceAtMost(constraints.minHeight - height)
        .coerceAtLeast(0)
    val width = (placedButton + placedStatus).maxOf { it.width }
    layout(width, maxOf(top + height, constraints.minHeight)) {
        placedButton.forEach { it.place((width - it.width) / 2, top) }
        placedStatus.forEach { it.place((width - it.width) / 2, top + placedButton.height()) }
    }
}

@Composable
private fun ScrollingColumn(modifier: Modifier, content: @Composable () -> Unit) = Column(
    modifier.verticalScroll(rememberScrollState()).padding(bottom = Spacing.xl),
    horizontalAlignment = Alignment.CenterHorizontally,
) { content() }
