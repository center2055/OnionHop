package io.github.center2055.onionhop.ui.home

import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawWithCache
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.PathMeasure
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.withTransform
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.unit.LayoutDirection
import io.github.center2055.onionhop.ui.theme.OnionHopTheme

// All numbers are in units of a drawing of this size.
private const val WIDTH = 320f
private const val HEIGHT = 300f
internal const val BULB_RATIO = WIDTH / HEIGHT

/** Where the line enters the outer layer. That layer fills from there. */
private const val OUTER_START = 0.635f

private const val HOP_RADIUS = 11f
private val LayerStroke = Stroke(15f, cap = StrokeCap.Round, join = StrokeJoin.Round)
private val LineStroke = Stroke(12f, cap = StrokeCap.Round, join = StrokeJoin.Round)
private val HaloStroke = Stroke(28f, cap = StrokeCap.Round, join = StrokeJoin.Round)
private val ArrowStroke = Stroke(6f, join = StrokeJoin.Round)

/**
 * The onion: its layers fill while Tor starts, and the line leads through them from the phone to the internet.
 * Screen readers skip it, because the words below say the same.
 *
 * [percent] (0..100), [route] (0..1) and [strength] (the opacity of the layers) are read only while drawing, so an
 * animation repeats nothing but that. The line cuts the layers with a gap in the colour of the [surface] below the
 * onion. Whatever is not filled yet has the colour [rest].
 */
@Composable
internal fun HopBulb(
    percent: () -> Float,
    route: () -> Float,
    strength: () -> Float,
    tone: BulbTone,
    surface: () -> Color,
    rest: () -> Color,
    modifier: Modifier = Modifier,
) {
    val colors = OnionHopTheme.colors
    val scheme = MaterialTheme.colorScheme
    val layerColor by animateColorAsState(
        when (tone) {
            BulbTone.ACTIVE, BulbTone.VERIFIED -> colors.bulbActive
            BulbTone.HOLD -> colors.hold
            BulbTone.FAILED -> scheme.error
        },
        label = "layers",
    )
    val lineColor by animateColorAsState(
        when (tone) {
            BulbTone.ACTIVE -> scheme.primary
            BulbTone.VERIFIED -> colors.sprout
            BulbTone.HOLD -> colors.hold
            BulbTone.FAILED -> scheme.error
        },
        // On success the line turns green when it is about to reach the arrow.
        animationSpec = tween(durationMillis = 220, delayMillis = if (tone == BulbTone.VERIFIED) 200 else 0),
        label = "line",
    )
    val isMirrored = LocalLayoutDirection.current == LayoutDirection.Rtl
    Spacer(
        modifier
            .aspectRatio(BULB_RATIO)
            .clearAndSetSemantics {}
            .drawWithCache {
                val layers = listOf(outerLayer(), layer(83f, 141.7f), layer(55f, 144.5f)).map(::PartialPath)
                val line = PartialPath(line())
                val hops = HOPS.map(line::pointAt)
                val scale = size.width / WIDTH
                onDrawBehind {
                    withTransform({
                        if (isMirrored) scale(-1f, 1f, center)
                        scale(scale, scale, Offset.Zero)
                    }) {
                        drawLayers(layers, percent(), rest(), layerColor.copy(alpha = strength()))
                        drawLine(line, hops, route(), rest(), lineColor, surface())
                    }
                }
            },
    )
}

private fun DrawScope.drawLayers(layers: List<PartialPath>, percent: Float, rest: Color, filled: Color) =
    layers.forEachIndexed { index, layer ->
        drawPath(layer.path, rest, style = LayerStroke)
        val fill = layerFill(index, percent)
        if (fill > 0f) drawPath(layer.part(if (index == 0) OUTER_START else 0f, fill), filled, style = LayerStroke)
    }

private fun DrawScope.drawLine(
    line: PartialPath,
    hops: List<Offset>,
    length: Float,
    rest: Color,
    active: Color,
    background: Color,
) {
    val isComplete = length >= 0.995f
    drawPath(line.path, background, style = HaloStroke)
    drawPath(ArrowHalo, background)
    drawPath(line.path, if (isComplete) active else rest, style = LineStroke)
    drawPath(Arrow, if (isComplete) active else rest)
    drawPath(Arrow, if (isComplete) active else rest, style = ArrowStroke)
    if (length > 0f && !isComplete) drawPath(line.part(0f, length), active, style = LineStroke)
    hops.forEachIndexed { index, center ->
        drawCircle(if (length >= HOPS[index]) active else rest, HOP_RADIUS, center)
        drawCircle(background, HOP_RADIUS / 2, center)
    }
}

/** Cuts pieces out of a path without creating a new one for every frame. */
private class PartialPath(val path: Path) {
    private val measure = PathMeasure().apply { setPath(path, forceClosed = false) }
    private val piece = Path()

    fun pointAt(position: Float): Offset = measure.getPosition(measure.length * position)

    /** [start] and [length] are parts of the whole. A piece that goes past the end continues at the beginning. */
    fun part(start: Float, length: Float): Path {
        if (length >= 1f) return path
        val end = start + length
        piece.reset()
        measure.getSegment(measure.length * start, measure.length * end.coerceAtMost(1f), piece)
        if (end > 1f) measure.getSegment(0f, measure.length * (end - 1f), piece)
        return piece
    }
}

private fun outerLayer() = Path().apply {
    moveTo(156f, 24f)
    cubicTo(156f, 56f, 186f, 68f, 212f, 86f)
    cubicTo(250f, 110f, 274f, 140f, 274f, 176f)
    cubicTo(274f, 236f, 222f, 282f, 160f, 282f)
    cubicTo(98f, 282f, 46f, 236f, 46f, 176f)
    cubicTo(46f, 140f, 70f, 110f, 108f, 86f)
    cubicTo(134f, 68f, 156f, 56f, 156f, 24f)
}

private fun layer(radius: Float, startDegrees: Float) = Path().apply {
    arcTo(Rect(Offset(160f, 176f), radius), startDegrees, sweepAngleDegrees = 359.9f, forceMoveTo = true)
}

private fun line() = Path().apply {
    moveTo(22f, 232f)
    cubicTo(20f, 256f, 38f, 264f, 58f, 254f)
    cubicTo(92f, 236f, 122f, 200f, 146f, 176f)
    cubicTo(156f, 166f, 166f, 166f, 176f, 176f)
    cubicTo(188f, 190f, 198f, 196f, 214f, 184f)
    cubicTo(244f, 162f, 268f, 128f, 292f, 92f)
}

private val Arrow = triangle(Offset(306.4f, 70.4f), Offset(273.1f, 84.2f), Offset(306.4f, 106.4f))
private val ArrowHalo = triangle(Offset(315.3f, 57.1f), Offset(254.3f, 83.7f), Offset(314.2f, 123.6f))

private fun triangle(a: Offset, b: Offset, c: Offset) = Path().apply {
    moveTo(a.x, a.y)
    lineTo(b.x, b.y)
    lineTo(c.x, c.y)
    close()
}
