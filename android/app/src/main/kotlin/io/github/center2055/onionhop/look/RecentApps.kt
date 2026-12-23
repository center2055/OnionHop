package io.github.center2055.onionhop.look

import android.app.Activity
import android.app.ActivityManager.TaskDescription
import android.os.Build
import android.view.WindowManager.LayoutParams.FLAG_SECURE
import androidx.appcompat.content.res.AppCompatResources
import androidx.core.graphics.drawable.toBitmap

/**
 * Left alone, the list of recent apps shows our own name, or the icon that the app was started with before a change.
 * With [isBlank] the picture of the screen is left out. Before Android 13 that also stops screenshots.
 */
internal fun Activity.showInRecentApps(look: AppLook, isBlank: Boolean) {
    val isShownAnyway = !look.isHidden && componentName.className == look.alias
    setTaskDescription(if (isShownAnyway) TaskDescription() else description(look))
    if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
        setRecentsScreenshotEnabled(!isBlank)
    } else {
        window.setFlags(if (isBlank) FLAG_SECURE else 0, FLAG_SECURE)
    }
}

@Suppress("DEPRECATION") // the replacement takes no bitmap, and launchers draw nothing else
private fun Activity.description(look: AppLook) =
    TaskDescription(getString(look.title), AppCompatResources.getDrawable(this, look.icon)?.toBitmap())
