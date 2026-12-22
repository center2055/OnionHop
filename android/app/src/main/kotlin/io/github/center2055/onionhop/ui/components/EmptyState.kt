package io.github.center2055.onionhop.ui.components

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.style.TextAlign
import io.github.center2055.onionhop.ui.theme.Spacing

/** In place of a list with nothing in it: why it is empty, and maybe a button that changes that. */
@Composable
fun EmptyState(text: String, modifier: Modifier = Modifier, action: @Composable () -> Unit = {}) = Column(
    modifier.fillMaxWidth().padding(horizontal = Spacing.s, vertical = Spacing.xxxl),
    verticalArrangement = Arrangement.spacedBy(Spacing.l),
    horizontalAlignment = Alignment.CenterHorizontally,
) {
    Text(
        text,
        color = MaterialTheme.colorScheme.onSurfaceVariant,
        style = MaterialTheme.typography.bodyMedium,
        textAlign = TextAlign.Center,
    )
    action()
}
