package io.github.center2055.onionhop.ui.settings

import androidx.annotation.StringRes
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalResources
import androidx.compose.ui.res.stringResource
import androidx.lifecycle.compose.LifecycleResumeEffect
import io.github.center2055.onionhop.OnionHopApp
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.boot.BootReceiver
import io.github.center2055.onionhop.look.appLook
import io.github.center2055.onionhop.settings.ChangeSettings
import io.github.center2055.onionhop.settings.ConnectionMode
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.settings.ThemeSetting
import io.github.center2055.onionhop.tile.canOfferTile
import io.github.center2055.onionhop.tile.offerTile
import io.github.center2055.onionhop.ui.Destination
import io.github.center2055.onionhop.ui.components.MainButton
import io.github.center2055.onionhop.ui.components.ScreenFrame
import io.github.center2055.onionhop.ui.components.SheetFrame
import kotlinx.coroutines.launch

/** Everything that opens as a sheet over the settings. */
internal enum class SettingsSheet { MODE, PORTS, THEME, LANGUAGE, RESET }

@Composable
fun SettingsScreen(settings: Settings, onChange: ChangeSettings, onOpen: (Destination) -> Unit) {
    val context = LocalContext.current
    val snackbar = remember { SnackbarHostState() }
    val scope = rememberCoroutineScope()
    val resources = LocalResources.current
    var connectsAfterRestart by remember { mutableStateOf(BootReceiver.isEnabled(context)) }
    val canAskForBackground = remember { context.canAskToRunInBackground() }
    var runsInBackground by remember { mutableStateOf(context.mayRunInBackground()) }
    var sheet by rememberSaveable { mutableStateOf<SettingsSheet?>(null) }

    fun say(@StringRes text: Int) {
        scope.launch { snackbar.showSnackbar(resources.getString(text)) }
    }

    LifecycleResumeEffect(context) {
        runsInBackground = context.mayRunInBackground()
        onPauseOrDispose {}
    }

    ScreenFrame(stringResource(R.string.settings_title), snackbar = snackbar) { padding ->
        SettingsList(
            settings = settings,
            onChange = onChange,
            connectsAfterRestart = connectsAfterRestart,
            onConnectAfterRestart = {
                BootReceiver.setEnabled(context, it)
                connectsAfterRestart = it
            },
            runsInBackground = if (canAskForBackground) runsInBackground else null,
            onRunInBackground = context::askToRunInBackground,
            language = chosenLanguage,
            onOpen = onOpen,
            onSheet = { sheet = it },
            onAddTile = if (canOfferTile() && !context.appLook().isHidden) ({ offerTile(context, ::say) }) else null,
            padding = padding,
        )
    }

    val close = { sheet = null }
    when (sheet) {
        SettingsSheet.MODE -> ChoiceSheet(
            title = stringResource(R.string.settings_mode),
            choices = ConnectionMode.entries.map { it to stringResource(it.title) },
            selected = settings.mode,
            onSelect = { mode -> onChange { it.copy(mode = mode) } },
            onDismiss = close,
        )
        SettingsSheet.PORTS -> ProxyPortsSheet(
            socksPort = settings.proxySocksPort,
            httpPort = settings.proxyHttpPort,
            onSave = { socks, http ->
                close()
                onChange { it.copy(proxySocksPort = socks, proxyHttpPort = http) }
            },
            onDismiss = close,
        )
        SettingsSheet.THEME -> ChoiceSheet(
            title = stringResource(R.string.settings_theme),
            choices = ThemeSetting.entries.map { it to stringResource(it.title) },
            selected = settings.theme,
            onSelect = { theme -> onChange { it.copy(theme = theme) } },
            onDismiss = close,
        )
        SettingsSheet.LANGUAGE -> ChoiceSheet(
            title = stringResource(R.string.settings_language),
            choices = listOf(null to stringResource(R.string.settings_language_system)) + APP_LANGUAGES.map { it to languageName(it) },
            selected = chosenLanguage,
            onSelect = {
                close()
                chosenLanguage = it
            },
            onDismiss = close,
        )
        SettingsSheet.RESET -> ResetSheet(
            onReset = {
                close()
                (context.applicationContext as OnionHopApp).forgetNetworks()
                say(R.string.settings_reset_done)
            },
            onDismiss = close,
        )
        null -> Unit
    }
}

@Composable
private fun ResetSheet(onReset: () -> Unit, onDismiss: () -> Unit) =
    SheetFrame(stringResource(R.string.settings_reset), onDismiss) {
        Text(stringResource(R.string.settings_reset_text), style = MaterialTheme.typography.bodyMedium)
        MainButton(stringResource(R.string.settings_reset_action), onReset)
    }
