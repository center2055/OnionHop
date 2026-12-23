package io.github.center2055.onionhop.ui.home

import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.VectorConverter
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
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.unit.Constraints
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.coerceAtLeast
import androidx.compose.ui.unit.coerceAtMost
import androidx.compose.ui.unit.coerceIn
import androidx.compose.ui.unit.dp
import io.github.center2055.onionhop.ui.theme.Spacing
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.launch

private val BULB_MIN = 96.dp
private val BULB_MAX = 300.dp

/** More distance would tear the rows away from the button. */
private val GAP_MAX = 96.dp

/** From here on the name of the app is too large to stand beside the tip of the bulb. */
private const val WIDE_NAME = 1.3f

/** [top] is where the bulb begins, [gap] the free space between the button and the rows. */
internal data class ColumnFit(val top: Dp, val bulb: Dp, val gap: Dp)

/**
 * The bulb gets what the texts and rows leave over of [height], so that nobody has to scroll in the usual states.
 * [rest] is the height of everything below the bulb and [name] that of the app's name. In low windows the bulb starts
 * beside the name instead of below it.
 */
internal fun fitColumn(height: Dp, name: Dp, rest: Dp, fontScale: Float): ColumnFit {
    val top = if (height < 640.dp && fontScale < WIDE_NAME) Spacing.m else name
    val free = height - top - rest
    val bulb = free.coerceIn(BULB_MIN, (height * 0.42f).coerceIn(BULB_MIN, BULB_MAX))
    val left = (free - bulb).coerceAtLeast(0.dp)
    val gap = left.coerceAtMost(GAP_MAX)
    return ColumnFit(top + (left - gap) / 2, bulb, gap)
}

/** Home in one column. The bulb moves to its new size when the [state] changes. */
@Composable
internal fun FittingColumn(
    height: Dp,
    state: Any,
    name: @Composable () -> Unit,
    bulb: @Composable () -> Unit,
    status: @Composable () -> Unit,
    rows: @Composable () -> Unit,
) {
    val fontScale = LocalDensity.current.fontScale
    val scope = rememberCoroutineScope()
    val size = remember { BulbSize(scope) }
    Layout(
        contents = listOf(name, bulb, status, rows),
        modifier = Modifier.verticalScroll(rememberScrollState()),
    ) { (nameParts, bulbParts, statusParts, rowParts), constraints ->
        val loose = constraints.copy(minWidth = 0, minHeight = 0)
        fun List<Measurable>.measured(limits: Constraints = loose) = map { it.measure(limits) }

        val placedName = nameParts.measured()
        val placedStatus = statusParts.measured()
        val placedRows = rowParts.measured()
        val bottom = Spacing.m.roundToPx()
        val rest = placedStatus.height() + placedRows.height() + bottom
        val fit = fitColumn(height, placedName.height().toDp(), rest.toDp(), fontScale)
        val bulbHeight = size.follow(fit.bulb, state).roundToPx()
        val placedBulb = bulbParts.measured(loose.copy(minHeight = bulbHeight, maxHeight = bulbHeight))

        val statusTop = fit.top.roundToPx() + bulbHeight
        // While the bulb still moves, the rows are already where they stay.
        val rowsTop = maxOf(
            statusTop + placedStatus.height(),
            (fit.top + fit.bulb + fit.gap).roundToPx() + placedStatus.height(),
        )
        val width = constraints.maxWidth
        layout(width, maxOf(rowsTop + placedRows.height() + bottom, height.roundToPx())) {
            fun List<Placeable>.placeAt(y: Int) = forEach {
                it.placeRelative(Alignment.CenterHorizontally.align(it.width, width, LayoutDirection.Ltr), y)
            }
            placedBulb.placeAt(fit.top.roundToPx())
            placedName.placeAt(0)
            placedStatus.placeAt(statusTop)
            placedRows.placeAt(rowsTop)
        }
    }
}

private fun List<Placeable>.height() = maxOfOrNull { it.height } ?: 0

/** Within one state it only shrinks, because notes come and go there and the button should stay where it is. */
private class BulbSize(private val scope: CoroutineScope) {
    private var shown: Animatable<Dp, *>? = null
    private var target = 0.dp
    private var state: Any? = null

    fun follow(wanted: Dp, state: Any): Dp {
        val size = shown ?: Animatable(wanted, Dp.VectorConverter).also {
            shown = it
            target = wanted
        }
        val next = if (state == this.state) minOf(target, wanted) else wanted
        this.state = state
        if (next != target) {
            target = next
            scope.launch { size.animateTo(next) }
        }
        return size.value
    }
}
