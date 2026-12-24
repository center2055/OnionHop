package io.github.center2055.onionhop.ui.home

import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.AnimationVector2D
import androidx.compose.animation.core.TwoWayConverter
import androidx.compose.foundation.layout.Box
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
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.unit.Constraints
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.DpSize
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.coerceAtLeast
import androidx.compose.ui.unit.coerceAtMost
import androidx.compose.ui.unit.coerceIn
import androidx.compose.ui.unit.dp
import io.github.center2055.onionhop.ui.components.RowGap
import io.github.center2055.onionhop.ui.theme.Spacing
import kotlin.math.sqrt
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.launch

private const val BUTTON_SHARE = 0.36f

/** What the button leaves over is shared between above it and below the state, so that both look equally large. */
private const val GAP_SHARE = 0.4f

/** More distance than this would tear the rows away from the state, so what is left over is above and below it all. */
private val SHARED_MAX = 240.dp

/** Between the name of the app and the circle beside it. */
private val NAME_GAP = Spacing.s

internal data class ButtonPlace(val top: Dp, val size: Dp)

/** [gap] is the free space between the state and the rows. */
internal data class ColumnFit(val button: ButtonPlace, val gap: Dp)

/**
 * The button gets what the texts and rows leave over of the [window], so that nobody has to scroll in the usual
 * states, but it is never smaller than [smallest]. [rest] is the height of everything below the button. The [name] of
 * the app, with its margins, stands in the corner beside the top of the circle, which must not touch it.
 */
internal fun fitColumn(window: DpSize, name: DpSize, rest: Dp, smallest: Dp): ColumnFit {
    val free = window.height - rest
    val largest = minOf(window.height * BUTTON_SHARE, ButtonMax, window.width - Spacing.cardMargin * 2)
        .coerceAtLeast(smallest)
    val corner = NameCorner(
        x = (window.width / 2 - (name.width - Spacing.textMargin)).coerceAtLeast(0.dp),
        y = name.height - Spacing.m,
    )
    val button = minOf(free - Spacing.m, corner.largestCircle(free)).coerceIn(smallest, largest)
    val top = maxOf(Spacing.m, corner.topOf(button))
    val left = (free - top - button).coerceAtLeast(0.dp)
    val shared = left.coerceAtMost(SHARED_MAX)
    val gap = shared * GAP_SHARE
    return ColumnFit(ButtonPlace(top + (shared - gap) + (left - shared) / 2, button), gap)
}

/**
 * What becomes of this place when the texts leave [free], for which alone [wanted] would be right. The button never
 * grows and moves only if it has to, because somebody may be about to press it.
 */
internal fun ButtonPlace.keptFor(free: Dp, wanted: ButtonPlace): ButtonPlace {
    if (top + size <= free) return this
    val size = minOf(size, wanted.size)
    return ButtonPlace(top = minOf(top, maxOf(free - size, wanted.top)), size)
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

/**
 * What stands below the button or beside it. [aboveBridge] are those of the [rows] that stand above the line with the
 * bridge, and [status] is told whether there is room for more than what is needed.
 */
internal class HomeParts(
    val status: @Composable (isRoomy: Boolean) -> Unit,
    val rows: @Composable () -> Unit,
    val aboveBridge: @Composable () -> Unit,
)

/**
 * Home in one column. The button and the line with the bridge have the place that is right for the [usual] parts and
 * for the [words] that it usually has, whatever Home shows. Only if the [shown] parts need more room, they give way,
 * and the button moves to its new place when the [state] changes.
 */
@Composable
internal fun FittingColumn(
    height: Dp,
    isRoomy: Boolean,
    state: Any,
    name: @Composable () -> Unit,
    button: @Composable () -> Unit,
    shown: HomeParts,
    usual: HomeParts,
    words: @Composable () -> Unit,
) {
    val scope = rememberCoroutineScope()
    val follower = remember(height) { PlaceFollower(scope) }
    Layout(
        contents = listOf(
            name, button, { shown.status(isRoomy) }, shown.rows, { Unseen(shown.aboveBridge) },
            { Unseen { usual.status(isRoomy) } }, { Unseen(usual.rows) }, { Unseen(usual.aboveBridge) }, words,
        ),
        modifier = Modifier.verticalScroll(rememberScrollState()),
    ) { parts, constraints ->
        val loose = constraints.copy(minWidth = 0, minHeight = 0)
        fun List<Measurable>.measured(limits: Constraints = loose) = map { it.measure(limits) }

        val width = constraints.maxWidth
        val buttonParts = parts[1]
        val placedName = parts[0].measured()
        val placedStatus = parts[2].measured()
        val placedRows = parts[3].measured()
        val aboveBridge = parts[4].measured().height()
        val usualStatus = parts[5].measured().height()
        val usualRows = parts[6].measured().height()
        val usualAboveBridge = parts[7].measured().height()

        val bottom = Spacing.m.roundToPx()
        val widest = width - (Spacing.cardMargin * 2).roundToPx()
        val smallest = buttonParts.maxOf { it.minIntrinsicHeight(widest) }.toDp()
        val usualSmallest = parts[8].maxOf { it.minIntrinsicHeight(widest) }.toDp()
        fun fitFor(rest: Dp, smallest: Dp) = fitColumn(
            DpSize(width.toDp(), height),
            DpSize((placedName.maxOfOrNull { it.width } ?: 0).toDp(), placedName.height().toDp()),
            rest, smallest,
        )
        val home = fitFor((usualStatus + usualRows + bottom).toDp(), maxOf(smallest, usualSmallest))
        val rest = (placedStatus.height() + placedRows.height() + bottom).toDp()
        val end = follower.follow(home.button.keptFor(height - rest, fitFor(rest, smallest).button), height - rest, state)
        val now = follower.now
        val placedButton = buttonParts.measured(loose.copy(minHeight = now.size.toPx().toInt(), maxWidth = widest))

        val statusTop = now.top.roundToPx() + placedButton.height()
        // While the button still moves, the rows are already where they stay.
        val lastStatusTop = maxOf(statusTop, end.top.roundToPx() + end.size.toPx().toInt())
        fun Int.withGap() = if (this == 0) 0 else this + RowGap.roundToPx()
        val usualRowsTop = (home.button.top + home.button.size + home.gap).roundToPx() + usualStatus
        val rowsTop = (usualRowsTop + usualAboveBridge.withGap() - aboveBridge.withGap())
            .coerceAtMost(height.roundToPx() - bottom - placedRows.height())
            .coerceAtLeast(lastStatusTop + placedStatus.height())
        layout(width, maxOf(rowsTop + placedRows.height() + bottom, height.roundToPx())) {
            fun List<Placeable>.placeAt(y: Int) = forEach {
                it.placeRelative(Alignment.CenterHorizontally.align(it.width, width, LayoutDirection.Ltr), y)
            }
            placedButton.placeAt(now.top.roundToPx())
            placedName.forEach { it.placeRelative(0, 0) }
            placedStatus.placeAt(statusTop)
            placedRows.placeAt(rowsTop)
        }
    }
}

/** For what is only measured and never placed. Screen readers must not find it. */
@Composable
internal fun Unseen(content: @Composable () -> Unit) = Box(Modifier.clearAndSetSemantics {}) { content() }

private fun List<Placeable>.height() = maxOfOrNull { it.height } ?: 0

/** Animates the button from its place in one state to that in the next. */
private class PlaceFollower(private val scope: CoroutineScope) {
    private var animated: Animatable<ButtonPlace, *>? = null
    private var target: ButtonPlace? = null
    private var state: Any? = null

    val now: ButtonPlace get() = checkNotNull(animated).value

    /** Returns where it is going. */
    fun follow(wanted: ButtonPlace, free: Dp, state: Any): ButtonPlace {
        val last = target
        val next = if (last != null && state == this.state) last.keptFor(free, wanted) else wanted
        this.state = state
        target = next
        val place = animated ?: Animatable(next, PlaceConverter).also { animated = it }
        if (last != null && next != last) scope.launch { place.animateTo(next) }
        return next
    }

    private companion object {
        val PlaceConverter = TwoWayConverter<ButtonPlace, AnimationVector2D>(
            { AnimationVector2D(it.top.value, it.size.value) },
            { ButtonPlace(it.v1.dp, it.v2.dp) },
        )
    }
}
