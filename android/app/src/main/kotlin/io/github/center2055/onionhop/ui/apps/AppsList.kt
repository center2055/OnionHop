package io.github.center2055.onionhop.ui.apps

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyListScope
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.material3.ListItem
import androidx.compose.material3.ListItemDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.res.pluralStringResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.unit.dp
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.ui.components.EmptyState
import io.github.center2055.onionhop.ui.components.RowGap
import io.github.center2055.onionhop.ui.components.RowPosition
import io.github.center2055.onionhop.ui.components.SectionHeader
import io.github.center2055.onionhop.ui.components.SwitchRow
import io.github.center2055.onionhop.ui.theme.OnionHopTheme
import io.github.center2055.onionhop.ui.theme.Spacing
import kotlinx.coroutines.delay

private const val LOADING_ROWS = 8
private const val LOADING_SHOWN_AFTER_MILLIS = 200L

internal fun LazyListScope.chosenCount(count: Int) = item(key = "count") {
    val text = when (count) {
        0 -> stringResource(R.string.apps_none_chosen)
        else -> pluralStringResource(R.plurals.apps_chosen, count, count)
    }
    SectionHeader(text)
}

/** [rowsBefore] belong to the same group. */
internal fun LazyListScope.appRows(
    apps: List<InstalledApp>,
    chosen: Set<String>,
    onAppChange: (packageName: String, isChosen: Boolean) -> Unit,
    icon: @Composable (packageName: String) -> Unit,
    rowsBefore: Int = 0,
) = itemsIndexed(apps, key = { _, app -> app.packageName }, contentType = { _, _ -> "app" }) { index, app ->
    SwitchRow(
        title = app.name,
        checked = app.packageName in chosen,
        onCheckedChange = { onAppChange(app.packageName, it) },
        position = RowPosition(rowsBefore + index, rowsBefore + apps.size),
        leading = { icon(app.packageName) },
    )
}

/** The switch that shows them stays above them. Without [onOpenChange] there is none. */
internal fun LazyListScope.systemApps(
    apps: List<InstalledApp>,
    isOpen: Boolean,
    onOpenChange: ((Boolean) -> Unit)?,
    chosen: Set<String>,
    onAppChange: (packageName: String, isChosen: Boolean) -> Unit,
    icon: @Composable (packageName: String) -> Unit,
) {
    val shown = if (isOpen) apps else emptyList()
    if (onOpenChange != null) {
        item(key = "system") {
            SwitchRow(
                title = stringResource(R.string.apps_show_system),
                checked = isOpen,
                onCheckedChange = onOpenChange,
                position = RowPosition(0, shown.size + 1),
                modifier = Modifier.padding(top = Spacing.xl),
                hint = stringResource(R.string.apps_show_system_hint),
            )
        }
    } else if (shown.isNotEmpty()) {
        item(key = "system title") { SectionHeader(stringResource(R.string.apps_system)) }
    }
    appRows(shown, chosen, onAppChange, icon, rowsBefore = if (onOpenChange != null) 1 else 0)
}

/** Only for reading. */
internal fun LazyListScope.appsWithOwnTor(
    apps: List<InstalledApp>,
    icon: @Composable (packageName: String) -> Unit,
) {
    if (apps.isEmpty()) return
    item(key = "own tor") { SectionHeader(stringResource(R.string.apps_own_tor)) }
    itemsIndexed(apps, key = { _, app -> app.packageName }, contentType = { _, _ -> "own tor" }) { index, app ->
        ListItem(
            headlineContent = { Text(app.name, style = MaterialTheme.typography.bodyLarge) },
            modifier = Modifier.clip(ListItemDefaults.segmentedShapes(index, apps.size).shape),
            supportingContent = {
                Text(stringResource(R.string.apps_own_tor_hint), style = MaterialTheme.typography.bodyMedium)
            },
            leadingContent = { icon(app.packageName) },
            colors = ListItemDefaults.colors(containerColor = OnionHopTheme.colors.card),
        )
    }
}

internal fun LazyListScope.noAppFound(query: String) = item(key = "nothing found") {
    EmptyState(stringResource(R.string.apps_no_match, query.trim()))
}

/** Appears late, because on most phones the list is there at once and grey rows would only flicker. */
internal fun LazyListScope.loadingApps() = item(key = "loading") {
    var isVisible by remember { mutableStateOf(false) }
    LaunchedEffect(Unit) {
        delay(LOADING_SHOWN_AFTER_MILLIS)
        isVisible = true
    }
    if (isVisible) LoadingRows()
}

@Composable
private fun LoadingRows() {
    val description = stringResource(R.string.apps_loading)
    Column(
        Modifier.padding(top = Spacing.xl).clearAndSetSemantics { contentDescription = description },
        verticalArrangement = Arrangement.spacedBy(RowGap),
    ) {
        repeat(LOADING_ROWS) { index ->
            Surface(
                shape = ListItemDefaults.segmentedShapes(index, LOADING_ROWS).shape,
                color = MaterialTheme.colorScheme.surfaceContainerHigh,
            ) { Spacer(Modifier.fillMaxWidth().height(56.dp)) }
        }
    }
}
