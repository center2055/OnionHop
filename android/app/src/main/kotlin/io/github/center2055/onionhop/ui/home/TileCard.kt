package io.github.center2055.onionhop.ui.home

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.ui.components.QuietButton
import io.github.center2055.onionhop.ui.theme.OnionHopTheme
import io.github.center2055.onionhop.ui.theme.Spacing

/** Shown after the first connection, until the user has answered. */
@Composable
internal fun TileCard(onAdd: () -> Unit, onDismiss: () -> Unit) = Surface(
    Modifier.widthIn(max = ColumnWidth).fillMaxWidth().padding(horizontal = Spacing.cardMargin).padding(bottom = Spacing.l),
    shape = MaterialTheme.shapes.large,
    color = OnionHopTheme.colors.card,
) {
    Column(Modifier.padding(Spacing.l), verticalArrangement = Arrangement.spacedBy(Spacing.s)) {
        Text(stringResource(R.string.home_tile), style = MaterialTheme.typography.titleMedium)
        Text(stringResource(R.string.home_tile_text), style = MaterialTheme.typography.bodyMedium)
        FlowRow(horizontalArrangement = Arrangement.spacedBy(Spacing.s)) {
            QuietButton(stringResource(R.string.home_tile_add), onAdd)
            TextButton(onDismiss) {
                Text(stringResource(R.string.home_tile_dismiss), style = MaterialTheme.typography.bodyLarge)
            }
        }
    }
}
