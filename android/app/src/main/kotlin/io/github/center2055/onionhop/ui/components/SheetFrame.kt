package io.github.center2055.onionhop.ui.components

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.Text
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import io.github.center2055.onionhop.ui.theme.Spacing

/** A sheet from the bottom with a title. Show it while a state is true and set that to false in [onDismiss]. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun SheetFrame(title: String, onDismiss: () -> Unit, content: @Composable ColumnScope.() -> Unit) = ModalBottomSheet(
    onDismissRequest = onDismiss,
    // Half open, the button at the end would be out of sight on a small screen.
    sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true),
    containerColor = MaterialTheme.colorScheme.background,
) { SheetContent(title, content) }

@Composable
internal fun SheetContent(title: String, content: @Composable ColumnScope.() -> Unit) = Column(
    Modifier
        .fillMaxWidth()
        .verticalScroll(rememberScrollState())
        .padding(start = Spacing.textMargin, end = Spacing.textMargin, bottom = Spacing.xl),
    verticalArrangement = Arrangement.spacedBy(Spacing.l),
) {
    Text(title, Modifier.semantics { heading() }, style = MaterialTheme.typography.titleLarge)
    content()
}
