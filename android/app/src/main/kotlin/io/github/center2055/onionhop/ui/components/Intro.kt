package io.github.center2055.onionhop.ui.components

import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import io.github.center2055.onionhop.ui.theme.Spacing

/** Text that explains a screen or a part of it. It starts where the text of the rows starts. */
@Composable
fun Intro(text: String, modifier: Modifier = Modifier) = Text(
    text,
    modifier = modifier.fillMaxWidth().padding(horizontal = Spacing.l, vertical = Spacing.s),
    color = MaterialTheme.colorScheme.onSurfaceVariant,
    style = MaterialTheme.typography.bodyMedium,
)
