package io.github.center2055.onionhop.ui.components

import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.widthIn
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.onClick
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.ui.theme.OnionHopTheme

private val MainButtonHeight = 60.dp
private val QuietButtonHeight = 48.dp

/**
 * The one big button of a screen or sheet. It is indigo only if it is [strong]: when pressing it is what most people
 * want now. TalkBack reads [clickLabel], such as "Double tap to connect to Tor".
 */
@Composable
fun MainButton(
    text: String,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    strong: Boolean = true,
    enabled: Boolean = true,
    clickLabel: String? = null,
) = Button(
    onClick = onClick,
    shapes = ButtonDefaults.shapesFor(MainButtonHeight),
    modifier = modifier
        .widthIn(max = 480.dp)
        .fillMaxWidth()
        .heightIn(min = MainButtonHeight)
        .semantics { onClick(clickLabel, action = null) },
    enabled = enabled,
    colors = if (strong) {
        ButtonDefaults.buttonColors(OnionHopTheme.colors.brand, OnionHopTheme.colors.onBrand)
    } else {
        ButtonDefaults.buttonColors(
            MaterialTheme.colorScheme.surfaceContainerHighest,
            MaterialTheme.colorScheme.onSurface,
        )
    },
) { Text(text, style = MaterialTheme.typography.titleMedium, textAlign = TextAlign.Center) }

/** For everything beside the main action. */
@Composable
fun QuietButton(text: String, onClick: () -> Unit, modifier: Modifier = Modifier, enabled: Boolean = true) = Button(
    onClick = onClick,
    shapes = ButtonDefaults.shapesFor(QuietButtonHeight),
    modifier = modifier.heightIn(min = QuietButtonHeight),
    enabled = enabled,
    colors = ButtonDefaults.buttonColors(
        MaterialTheme.colorScheme.secondaryContainer,
        MaterialTheme.colorScheme.onSecondaryContainer,
    ),
) { Text(text, style = MaterialTheme.typography.bodyLarge, textAlign = TextAlign.Center) }

@Composable
fun BackButton(onClick: () -> Unit) = IconButton(onClick) {
    Icon(painterResource(R.drawable.ic_back), stringResource(R.string.back))
}
