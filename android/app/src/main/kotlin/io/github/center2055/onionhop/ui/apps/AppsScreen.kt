package io.github.center2055.onionhop.ui.apps

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.tooling.preview.Preview
import androidx.lifecycle.compose.LifecycleStartEffect
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.viewmodel.compose.viewModel
import io.github.center2055.onionhop.OnionHopApp
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.settings.ChangeSettings
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.ui.components.ChoiceButtons
import io.github.center2055.onionhop.ui.components.RowGap
import io.github.center2055.onionhop.ui.components.ScreenFrame
import io.github.center2055.onionhop.ui.components.SearchField
import io.github.center2055.onionhop.ui.theme.OnionHopTheme
import io.github.center2055.onionhop.ui.theme.Spacing
import io.github.center2055.onionhop.vpn.AppRule

/** Which apps go through Tor. With [lockdown] Android blocks the others. */
@Composable
fun AppsScreen(settings: Settings, lockdown: Boolean, onChange: ChangeSettings) {
    val app = LocalContext.current.applicationContext as OnionHopApp
    val iconPixels = with(LocalDensity.current) { AppIconSize.roundToPx() }
    val model = viewModel { AppsViewModel(InstalledApps(app), AppIcons(app.packageManager, iconPixels)) }
    LifecycleStartEffect(model) {
        model.refresh()
        onStopOrDispose {}
    }
    val apps by model.apps.collectAsStateWithLifecycle()

    ScreenFrame(stringResource(R.string.apps_title)) { padding ->
        AppsContent(
            apps = apps,
            rule = settings.apps,
            blocksOthers = lockdown,
            onModeChange = { mode -> onChange { it.withAppMode(mode) } },
            onAppChange = { name, isChosen -> onChange { it.copy(apps = it.apps.withApp(name, isChosen)) } },
            icon = { AppIcon(it, model.icons) },
            padding = padding,
        )
    }
}

/** [apps] is null while the list is being read. */
@Composable
internal fun AppsContent(
    apps: List<InstalledApp>?,
    rule: AppRule,
    blocksOthers: Boolean,
    onModeChange: (AppMode) -> Unit,
    onAppChange: (packageName: String, isChosen: Boolean) -> Unit,
    icon: @Composable (packageName: String) -> Unit,
    padding: PaddingValues,
) {
    var query by rememberSaveable { mutableStateOf("") }
    var showSystem by rememberSaveable { mutableStateOf(false) }
    val isSearching = query.isNotBlank()
    // Not updated with every tap, or rows would jump away from under the finger.
    val first = remember(rule.mode, isSearching, showSystem) { rule.chosen }
    val sections = remember(apps, query, first) { apps?.let { appSections(it, query, first) } }
    val chosenCount = remember(apps, rule) { apps.orEmpty().count { it.packageName in rule.chosen } }

    LazyColumn(contentPadding = padding, verticalArrangement = Arrangement.spacedBy(RowGap)) {
        item(key = "mode") {
            ChoiceButtons(AppMode.entries, rule.mode, onModeChange) { stringResource(it.label) }
        }
        item(key = "notice") {
            Box(Modifier.padding(vertical = Spacing.l)) {
                ModeNotice(rule.mode, nothingChosen = apps != null && chosenCount == 0, blocksOthers)
            }
        }
        if (rule.mode == AppMode.ALL) {
            if (sections != null) appsWithOwnTor(sections.withOwnTor, icon)
            return@LazyColumn
        }
        item(key = "search") { SearchField(query, { query = it }, stringResource(R.string.apps_search)) }
        when {
            sections == null -> loadingApps()
            sections.isEmpty -> noAppFound(query)
            else -> {
                chosenCount(chosenCount)
                appRows(sections.main, rule.chosen, onAppChange, icon)
                systemApps(
                    apps = sections.system,
                    // Whoever searches wants to find the app, wherever it is.
                    isOpen = showSystem || isSearching,
                    onOpenChange = if (isSearching) null else ({ showSystem = it }),
                    chosen = rule.chosen,
                    onAppChange = onAppChange,
                    icon = icon,
                )
                appsWithOwnTor(sections.withOwnTor, icon)
            }
        }
    }
}

@Preview(name = "Only chosen", heightDp = 1100)
@Preview(name = "Only chosen, large text", heightDp = 1600, fontScale = 2f)
@Preview(name = "Only chosen, right to left", heightDp = 1100, locale = "fa")
@Composable
private fun OnlyChosenPreview() = AppsPreview(AppRule.Only(setOf("com.example.chat")))

@Preview(name = "All apps")
@Composable
private fun AllAppsPreview() = AppsPreview(AppRule.All)

@Composable
private fun AppsPreview(rule: AppRule) = OnionHopTheme {
    val apps = listOf(
        InstalledApp("Bank", "com.example.bank", isSystem = false),
        InstalledApp("Chat", "com.example.chat", isSystem = false),
        InstalledApp("Tor Browser", "org.torproject.torbrowser", isSystem = false),
        InstalledApp("Updater", "com.example.updater", isSystem = true),
    )
    ScreenFrame("Apps") { AppsContent(apps, rule, false, {}, { _, _ -> }, { IconPlaceholder() }, it) }
}
