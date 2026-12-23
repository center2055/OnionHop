package io.github.center2055.onionhop.ui

import androidx.compose.foundation.Image
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawing
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.tooling.preview.Preview
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.appcompat.content.res.AppCompatResources
import androidx.core.graphics.drawable.toBitmap
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.look.AppLook
import io.github.center2055.onionhop.ui.components.MainButton
import io.github.center2055.onionhop.ui.theme.OnionHopTheme
import io.github.center2055.onionhop.ui.theme.Spacing

/**
 * In place of the app until the screen lock is confirmed, and behind Android's question for it. Says only the [look].
 * The question itself can say more, see `lockQuestionNamesApp()`.
 */
@Composable
fun LockScreen(look: AppLook, onUnlock: () -> Unit) =
    Surface(Modifier.fillMaxSize(), color = MaterialTheme.colorScheme.background) {
        Column(
            Modifier
                .windowInsetsPadding(WindowInsets.safeDrawing)
                .verticalScroll(rememberScrollState())
                .padding(horizontal = Spacing.textMargin, vertical = Spacing.xl),
            verticalArrangement = Arrangement.spacedBy(Spacing.l, Alignment.CenterVertically),
            horizontalAlignment = Alignment.CenterHorizontally,
        ) {
            LookIcon(look, 72.dp)
            Text(
                stringResource(look.title),
                Modifier.semantics { heading() },
                style = MaterialTheme.typography.headlineSmall,
            )
            Text(
                stringResource(R.string.lock_text),
                Modifier.padding(bottom = Spacing.l),
                color = MaterialTheme.colorScheme.onSurfaceVariant,
                style = MaterialTheme.typography.bodyLarge,
                textAlign = TextAlign.Center,
            )
            MainButton(stringResource(R.string.lock_open), onUnlock)
        }
    }

/** In the shape that this phone gives to all icons. */
@Composable
internal fun LookIcon(look: AppLook, size: Dp) {
    val context = LocalContext.current
    val pixels = with(LocalDensity.current) { size.roundToPx() }
    val icon = remember(look, pixels) {
        AppCompatResources.getDrawable(context, look.icon)?.toBitmap(pixels, pixels)?.asImageBitmap()
    }
    if (icon != null) Image(icon, contentDescription = null, Modifier.size(size))
}

@Preview
@Composable
private fun LockScreenPreview() = OnionHopTheme { LockScreen(AppLook.NOTES) {} }
