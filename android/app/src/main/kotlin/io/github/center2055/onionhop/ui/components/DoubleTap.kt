package io.github.center2055.onionhop.ui.components

import android.os.SystemClock
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember

private const val DOUBLE_TAP_MILLIS = 400L

/**
 * For a button that changes its meaning at once, so that the second half of a double tap would undo the first. What this
 * returns runs the first of two quick taps only.
 */
@Composable
fun rememberFirstTapOnly(): (onTap: () -> Unit) -> Unit = remember {
    var tappedAt = 0L
    { onTap ->
        val now = SystemClock.uptimeMillis()
        if (now - tappedAt >= DOUBLE_TAP_MILLIS) {
            tappedAt = now
            onTap()
        }
    }
}
