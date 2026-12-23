package io.github.center2055.onionhop.ui.home

import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.AnimationVector3D
import androidx.compose.animation.core.TwoWayConverter
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.layout.Layout
import androidx.compose.ui.layout.Measurable
import androidx.compose.ui.layout.Placeable
import androidx.compose.ui.unit.Constraints
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.DpSize
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.coerceAtLeast
import androidx.compose.ui.unit.coerceAtMost
import androidx.compose.ui.unit.coerceIn
import androidx.compose.ui.unit.dp
import io.github.center2055.onionhop.ui.theme.Spacing
import kotlin.math.sqrt
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.launch

private val BUTTON_MAX = 300.dp
private const val BUTTON_SHARE = 0.46f

/** More distance would tear the rows away from the state. */
private val GAP_MAX = 96.dp

/** Between the name of the app and the circle beside it. */
private val NAME_GAP = Spacing.s

/** [top] is where the round button begins, [gap] the free space between the state and the rows. */
internal data class ColumnFit(val top: Dp, val button: Dp, val gap: Dp)

/**
 * The button gets what the texts and rows leave over of the [window], so that nobody has to scroll in the usual
 * states, but it is never smaller than [smallest]. [rest] is the height of everything below the button. The [name] of
 * the app, with its margins, stands in the corner beside the top of the circle, which must not touch it.
 */
internal fun fitColumn(window: DpSize, name: DpSize, rest: Dp, smallest: Dp): ColumnFit {
    val free = window.height - rest
    val largest = minOf(window.height * BUTTON_SHARE, BUTTON_MAX, window.width - Spacing.cardMargin * 2)
        .coerceAtLeast(smallest)
    val corner = NameCorner(
        x = (window.width / 2 - (name.width - Spacing.textMargin)).coerceAtLeast(0.dp),
        y = name.height - Spacing.m,
    )
    val button = minOf(free - Spacing.m, corner.largestCircle(free)).coerceIn(smallest, largest)
    val top = maxOf(Spacing.m, corner.topOf(button))
    val left = (free - top - button).coerceAtLeast(0.dp)
    val gap = left.coerceAtMost(GAP_MAX)
    return ColumnFit(top + (left - gap) / 2, button, gap)
}

/**
 * What becomes of this fit when the texts change within one state and leave [free], for which alone [wanted] would be
 * right. The button never grows and moves only if it has to, because somebody may be about to press it.
 */
internal fun ColumnFit.keptFor(free: Dp, wanted: ColumnFit): ColumnFit {
    val button = minOf(button, wanted.button)
    val top = minOf(top, maxOf(free - button, wanted.top))
    return ColumnFit(top, button, gap = (free - top - button).coerceIn(0.dp, GAP_MAX))
}

/** The corner of the name that is closest to the circle: [x] from the middle of the window, [y] from its top. */
private class NameCorner(private val x: Dp, private val y: Dp) {
    /** The highest place for a circle, from the distance between its centre and the corner. */
    fun topOf(diameter: Dp): Dp {
        val reach = (diameter / 2 + NAME_GAP).value
        return y - diameter / 2 + sqrt((reach * reach - x.value * x.value).coerceAtLeast(0f)).dp
    }

    /** The diameter with which [topOf] leaves the circle ending at [bottom]. */
    fun largestCircle(bottom: Dp): Dp {
        val below = (bottom - y).coerceAtLeast(0.dp).value
        val gap = NAME_GAP.value
        return ((below * below + x.value * x.value - gap * gap) / (below + gap)).dp
    }
}

/** Home in one column. The button moves to its new size when the [state] changes. */
@Composable
internal fun FittingColumn(
    height: Dp,
    state: Any,
    name: @Composable () -> Unit,
    button: @Composable () -> Unit,
    status: @Composable () -> Unit,
    rows: @Composable () -> Unit,
) {
    val scope = rememberCoroutineScope()
    val follower = remember(height) { FitFollower(scope) }
    Layout(
        contents = listOf(name, button, status, rows),
        modifier = Modifier.verticalScroll(rememberScrollState()),
    ) { (nameParts, buttonParts, statusParts, rowParts), constraints ->
        val loose = constraints.copy(minWidth = 0, minHeight = 0)
        fun List<Measurable>.measured(limits: Constraints = loose) = map { it.measure(limits) }

        val width = constraints.maxWidth
        val placedName = nameParts.measured()
        val placedStatus = statusParts.measured()
        val placedRows = rowParts.measured()
        val bottom = Spacing.m.roundToPx()
        val rest = (placedStatus.height() + placedRows.height() + bottom).toDp()
        val widest = width - (Spacing.cardMargin * 2).roundToPx()
        val wanted = fitColumn(
            DpSize(width.toDp(), height),
            DpSize((placedName.maxOfOrNull { it.width } ?: 0).toDp(), placedName.height().toDp()),
            rest,
            smallest = buttonParts.maxOf { it.minIntrinsicHeight(widest) }.toDp(),
        )
        val fit = follower.follow(wanted, height - rest, state)
        val shown = follower.shown
        val placedButton = buttonParts.measured(loose.copy(minHeight = shown.button.roundToPx(), maxWidth = widest))

        val statusTop = shown.top.roundToPx() + placedButton.height()
        // While the button still moves, the rows are already where they stay.
        val rowsTop = maxOf(statusTop, (fit.top + fit.button + fit.gap).roundToPx()) + placedStatus.height()
        layout(width, maxOf(rowsTop + placedRows.height() + bottom, height.roundToPx())) {
            fun List<Placeable>.placeAt(y: Int) = forEach {
                it.placeRelative(Alignment.CenterHorizontally.align(it.width, width, LayoutDirection.Ltr), y)
            }
            placedButton.placeAt(shown.top.roundToPx())
            placedName.forEach { it.placeRelative(0, 0) }
            placedStatus.placeAt(statusTop)
            placedRows.placeAt(rowsTop)
        }
    }
}

private fun List<Placeable>.height() = maxOfOrNull { it.height } ?: 0

/** Animates from the fit of one state to that of the next. */
private class FitFollower(private val scope: CoroutineScope) {
    private var animated: Animatable<ColumnFit, *>? = null
    private var target: ColumnFit? = null
    private var state: Any? = null

    val shown: ColumnFit get() = checkNotNull(animated).value

    /** Returns where it is going. */
    fun follow(wanted: ColumnFit, free: Dp, state: Any): ColumnFit {
        val last = target
        val next = if (last != null && state == this.state) last.keptFor(free, wanted) else wanted
        this.state = state
        target = next
        val fit = animated ?: Animatable(next, FitConverter).also { animated = it }
        if (last != null && next != last) scope.launch { fit.animateTo(next) }
        return next
    }

    private companion object {
        val FitConverter = TwoWayConverter<ColumnFit, AnimationVector3D>(
            { AnimationVector3D(it.top.value, it.button.value, it.gap.value) },
            { ColumnFit(it.v1.dp, it.v2.dp, it.v3.dp) },
        )
    }
}
