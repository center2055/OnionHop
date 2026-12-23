package io.github.center2055.onionhop.ui.bridge

import androidx.activity.compose.LocalActivity
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.rememberUpdatedState
import androidx.lifecycle.compose.LifecycleStartEffect

/** Calls [action] when the user leaves the screen or the app. Turning the phone is neither, though both look alike. */
@Composable
internal fun OnLeave(action: () -> Unit) {
    val activity = LocalActivity.current
    val latest by rememberUpdatedState(action)
    LifecycleStartEffect(activity) {
        onStopOrDispose { if (activity?.isChangingConfigurations != true) latest() }
    }
}
