package io.github.center2055.onionhop.gallery

import android.content.res.Configuration
import android.view.View
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.consumeWindowInsets
import androidx.compose.foundation.layout.requiredSize
import androidx.compose.foundation.layout.safeDrawing
import androidx.compose.foundation.layout.wrapContentSize
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.graphics.layer.GraphicsLayer
import androidx.compose.ui.graphics.layer.drawLayer
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.platform.LocalResources
import androidx.compose.ui.platform.LocalWindowInfo
import androidx.compose.ui.platform.WindowInfo
import androidx.compose.ui.unit.Density
import androidx.compose.ui.unit.IntSize
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.dp
import io.github.center2055.onionhop.settings.ThemeSetting
import java.util.Locale

/** A window and what the phone is set to. [width] and [height] are in dp. */
internal data class Frame(
    val name: String,
    val width: Int,
    val height: Int,
    val theme: ThemeSetting = ThemeSetting.LIGHT,
    val fontScale: Float = 1f,
    val locale: Locale = Locale.ENGLISH,
) {
    val pixels: Pair<Int, Int> get() = width * PIXELS_PER_DP to height * PIXELS_PER_DP

    companion object {
        /** For every screen. The wide one is an emulator on a PC. */
        val All = listOf(
            Frame("phone-light", 412, 892),
            Frame("phone-dark", 412, 892, ThemeSetting.DARK),
            Frame("wide-light", 1138, 640),
            Frame("wide-dark", 1138, 640, ThemeSetting.DARK),
        )

        /** What the bars of the system leave over on a phone with 360 x 640 dp, a common small size. */
        val Short = Frame("short-german", 360, 616, ThemeSetting.DARK, locale = Locale.GERMAN)

        /** For the main screens. The words of German and Russian are long, and these two phones are small. */
        val Special = listOf(
            Frame("large-text", 412, 892, fontScale = 2f),
            Frame("right-to-left", 412, 892, locale = Locale.forLanguageTag("fa")),
            Frame("small-german", 320, 640, locale = Locale.GERMAN),
            Frame("small-russian", 360, 720, locale = Locale.forLanguageTag("ru")),
            Short,
            Short.copy(name = "short-arabic", locale = Locale.forLanguageTag("ar")),
        )

        /** The narrowest phones with the largest text, for what is hardest to fit in. */
        val Narrow = listOf(
            Frame("narrow-german", 320, 640, fontScale = 2f, locale = Locale.GERMAN),
            Frame("narrow-russian", 320, 640, fontScale = 2f, locale = Locale.forLanguageTag("ru")),
        )
    }
}

private const val PIXELS_PER_DP = 2

/**
 * Shows [content] as if the window had the size of the [frame], even if the screen is smaller, and records it in the
 * [layer]. Dialogs are windows of their own and would not get in there.
 */
@Composable
internal fun FixedWindow(frame: Frame, layer: GraphicsLayer, content: @Composable () -> Unit) {
    val context = LocalContext.current
    val current = LocalConfiguration.current
    val configuration = remember(frame) { Configuration(current).adapted(frame) }
    val adapted = remember(configuration) { context.createConfigurationContext(configuration) }
    val isRightToLeft = configuration.layoutDirection == View.LAYOUT_DIRECTION_RTL
    CompositionLocalProvider(
        LocalConfiguration provides configuration,
        LocalResources provides adapted.resources,
        // Made by Android, because it does not enlarge big text as much as small text.
        LocalDensity provides remember(adapted) { Density(adapted) },
        LocalLayoutDirection provides if (isRightToLeft) LayoutDirection.Rtl else LayoutDirection.Ltr,
        LocalWindowInfo provides remember(frame) { FixedWindowInfo(frame) },
    ) {
        Box(
            Modifier
                .wrapContentSize(Alignment.TopStart, unbounded = true)
                .requiredSize(frame.width.dp, frame.height.dp)
                .drawWithContent {
                    layer.record { this@drawWithContent.drawContent() }
                    drawLayer(layer)
                }
                .consumeWindowInsets(WindowInsets.safeDrawing),
        ) { content() }
    }
}

private fun Configuration.adapted(frame: Frame) = apply {
    screenWidthDp = frame.width
    screenHeightDp = frame.height
    smallestScreenWidthDp = minOf(frame.width, frame.height)
    orientation =
        if (frame.width > frame.height) Configuration.ORIENTATION_LANDSCAPE else Configuration.ORIENTATION_PORTRAIT
    densityDpi = PIXELS_PER_DP * 160
    fontScale = frame.fontScale
    setLocale(frame.locale)
}

private class FixedWindowInfo(frame: Frame) : WindowInfo {
    override val isWindowFocused = true
    override val containerSize = frame.pixels.let { (width, height) -> IntSize(width, height) }
}
