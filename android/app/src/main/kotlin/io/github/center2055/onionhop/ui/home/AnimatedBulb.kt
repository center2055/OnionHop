package io.github.center2055.onionhop.ui.home

import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.AnimationSpec
import androidx.compose.animation.core.AnimationVector1D
import androidx.compose.animation.core.FastOutSlowInEasing
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.tween
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import io.github.center2055.onionhop.ui.theme.LocalReducedMotion

private val Fill = spring<Float>(dampingRatio = 0.8f, stiffness = 200f)
private val Drain = tween<Float>(durationMillis = 250)
private val Arrive = tween<Float>(durationMillis = 420, easing = FastOutSlowInEasing)
private val Pop = spring<Float>(dampingRatio = 0.6f, stiffness = 800f)

private const val VERIFYING_MILLIS = 900
private const val VERIFYING_REACH = 0.05f
private const val HOLDING_MILLIS = 1_200
private const val HOLDING_FADE = 0.4f

/**
 * Moves the bulb from one [look] to the next. A bulb that comes on the screen starts with its look of the moment.
 * [surface] and [rest] are the colours of [HopBulb].
 */
@Composable
internal fun AnimatedBulb(look: BulbLook, surface: () -> Color, rest: () -> Color, modifier: Modifier = Modifier) {
    val percent = remember { Animatable(look.percent) }
    val route = remember { Animatable(look.route) }
    LaunchedEffect(look.percent) { percent.moveTo(look.percent, Fill) }
    LaunchedEffect(look.route) { route.moveTo(look.route, if (look.tone == BulbTone.VERIFIED) Arrive else Fill) }

    val wave = wave(look.motion)
    val reach = if (look.motion == BulbMotion.VERIFYING) VERIFYING_REACH else 0f
    val fade = if (look.motion == BulbMotion.HOLDING) HOLDING_FADE else 0f
    val scale = popOnSuccess(look.tone)
    HopBulb(
        percent = { percent.value.coerceIn(0f, 100f) },
        route = { (route.value + reach * (2 * wave() - 1)).coerceIn(0f, 1f) },
        strength = { 1f - fade * wave() },
        tone = look.tone,
        surface = surface,
        rest = rest,
        modifier = modifier.graphicsLayer {
            scaleX = scale()
            scaleY = scale()
        },
    )
}

/** Up with a soft spring. Down, so for a new attempt or after disconnecting, quickly. */
private suspend fun Animatable<Float, AnimationVector1D>.moveTo(target: Float, up: AnimationSpec<Float>) {
    animateTo(target, if (target < value) Drain else up)
}

/** Between 0 and 1 and back for as long as [motion] lasts. Without animations it rests where it does nothing. */
@Composable
private fun wave(motion: BulbMotion): () -> Float {
    if (motion == BulbMotion.STILL || LocalReducedMotion.current) {
        val rest = if (motion == BulbMotion.VERIFYING) 0.5f else 0f
        return { rest }
    }
    val millis = if (motion == BulbMotion.VERIFYING) VERIFYING_MILLIS else HOLDING_MILLIS
    val wave = rememberInfiniteTransition(label = "wave")
        .animateFloat(0f, 1f, infiniteRepeatable(tween(millis), RepeatMode.Reverse), label = "wave")
    return { wave.value }
}

/** One small jump at the moment of success, not when Home is opened later. */
@Composable
private fun popOnSuccess(tone: BulbTone): () -> Float {
    val scale = remember { Animatable(1f) }
    var last by remember { mutableStateOf(tone) }
    val isReduced = LocalReducedMotion.current
    LaunchedEffect(tone) {
        val succeeded = tone == BulbTone.VERIFIED && last != BulbTone.VERIFIED
        last = tone
        if (succeeded && !isReduced) {
            scale.animateTo(1.03f, Pop)
            scale.animateTo(1f, Pop)
        }
    }
    return { scale.value }
}
