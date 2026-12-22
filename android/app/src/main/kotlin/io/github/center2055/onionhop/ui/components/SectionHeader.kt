package io.github.center2055.onionhop.ui.components

import androidx.compose.foundation.layout.padding
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import io.github.center2055.onionhop.ui.theme.Spacing

/** Above a group of rows. Brings its own space to the group before it. */
@Composable
fun SectionHeader(text: String, modifier: Modifier = Modifier) = Text(
    text,
    modifier = modifier
        .padding(start = Spacing.l, end = Spacing.l, top = Spacing.xl, bottom = Spacing.s)
        .semantics { heading() },
    color = MaterialTheme.colorScheme.primary,
    style = MaterialTheme.typography.labelLarge,
)
