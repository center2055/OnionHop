package io.github.center2055.onionhop.ui.theme

import androidx.compose.animation.ContentTransform
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.slideInHorizontally
import androidx.compose.animation.slideOutHorizontally
import androidx.compose.animation.togetherWith
import androidx.compose.runtime.staticCompositionLocalOf

/**
 * True if the user has turned animations off in Android's settings. Compose then already jumps to the end of every
 * animation. Only loops and effects without a meaning have to ask for this and stay away.
 */
val LocalReducedMotion = staticCompositionLocalOf { false }

/** How one screen follows another. */
object ScreenMotion {
    const val DISTANCE_DP = 24
    private const val MILLIS = 200

    /** Between the destinations of the navigation bar, which lie side by side. */
    val switch: ContentTransform get() = fadeIn(tween(MILLIS)) togetherWith fadeOut(tween(MILLIS))

    /** Deeper into the app or, with a negative [distance], back. In pixels, against the reading direction. */
    fun slide(distance: Int): ContentTransform =
        fadeIn(tween(MILLIS)) + slideInHorizontally(tween(MILLIS)) { distance } togetherWith
            fadeOut(tween(MILLIS)) + slideOutHorizontally(tween(MILLIS)) { -distance }
}
