package io.github.center2055.onionhop.ui.apps

import android.content.pm.PackageManager
import android.util.LruCache
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.produceState
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.unit.dp
import androidx.core.graphics.drawable.toBitmap
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

internal val AppIconSize = 40.dp

/** Draws the icons of apps and keeps the last ones, about ten screens full. */
class AppIcons(private val packageManager: PackageManager, private val sizePixels: Int) {
    private val cache = LruCache<String, ImageBitmap>(CACHED_ICONS)

    /** A few at a time, so that quick scrolling leaves the phone some room. */
    private val loader = Dispatchers.IO.limitedParallelism(PARALLEL_LOADS)

    fun cached(packageName: String): ImageBitmap? = cache[packageName]

    /** Null if the app is gone. */
    suspend fun load(packageName: String): ImageBitmap? = cached(packageName) ?: withContext(loader) {
        try {
            packageManager.getApplicationIcon(packageName).toBitmap(sizePixels, sizePixels).asImageBitmap()
                .also { cache.put(packageName, it) }
        } catch (_: PackageManager.NameNotFoundException) {
            null
        }
    }

    private companion object {
        const val CACHED_ICONS = 100
        const val PARALLEL_LOADS = 4
    }
}

@Composable
internal fun AppIcon(packageName: String, icons: AppIcons) {
    val icon by produceState(icons.cached(packageName), packageName) { value = icons.load(packageName) }
    when (val image = icon) {
        null -> IconPlaceholder()
        else -> Image(image, contentDescription = null, Modifier.size(AppIconSize))
    }
}

@Composable
internal fun IconPlaceholder() =
    Box(Modifier.size(AppIconSize).background(MaterialTheme.colorScheme.surfaceContainerHighest, CircleShape))
