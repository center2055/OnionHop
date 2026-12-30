package io.github.center2055.onionhop.ui.settings

import androidx.annotation.StringRes
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.tooling.preview.Preview
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.countryName
import io.github.center2055.onionhop.settings.ChangeSettings
import io.github.center2055.onionhop.settings.ConnectionMode
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.settings.ThemeSetting
import io.github.center2055.onionhop.textLocale
import io.github.center2055.onionhop.ui.Destination
import io.github.center2055.onionhop.ui.bridge.bridgeChoice
import io.github.center2055.onionhop.ui.components.LinkRow
import io.github.center2055.onionhop.ui.components.RowGap
import io.github.center2055.onionhop.ui.components.RowPosition
import io.github.center2055.onionhop.ui.components.ScreenFrame
import io.github.center2055.onionhop.ui.components.SectionHeader
import io.github.center2055.onionhop.ui.components.SwitchRow
import io.github.center2055.onionhop.ui.theme.OnionHopTheme
import io.github.center2055.onionhop.ui.theme.systemColoursAvailable

/**
 * [runsInBackground] is null if the phone does not let the user choose that. [onAddTile] is null if Android cannot be
 * asked to add the tile.
 */
@Composable
internal fun SettingsList(
    settings: Settings,
    onChange: ChangeSettings,
    connectsAfterRestart: Boolean,
    onConnectAfterRestart: (Boolean) -> Unit,
    runsInBackground: Boolean?,
    onRunInBackground: () -> Unit,
    language: String?,
    onOpen: (Destination) -> Unit,
    onSheet: (SettingsSheet) -> Unit,
    onAddTile: (() -> Unit)?,
    padding: PaddingValues,
) = Column(
    Modifier.verticalScroll(rememberScrollState()).padding(padding),
    verticalArrangement = Arrangement.spacedBy(RowGap),
) {
    SectionHeader(stringResource(R.string.settings_connection))
    ConnectionRows(
        settings, onChange, connectsAfterRestart, onConnectAfterRestart, runsInBackground, onRunInBackground,
        onOpen, onSheet, onAddTile,
    )
    SectionHeader(stringResource(R.string.settings_privacy))
    PrivacyRows(settings, onChange, onOpen)
    SectionHeader(stringResource(R.string.settings_look))
    LookRows(settings, onChange, language, onSheet)
    SectionHeader(stringResource(R.string.settings_help))
    LinkRow(
        title = stringResource(R.string.logs_title),
        onClick = { onOpen(Destination.LOGS) },
        position = RowPosition(0, 2),
        hint = stringResource(R.string.settings_log_hint),
    )
    LinkRow(stringResource(R.string.about_title), { onOpen(Destination.ABOUT) }, RowPosition(1, 2))
}

@Composable
private fun ConnectionRows(
    settings: Settings,
    onChange: ChangeSettings,
    connectsAfterRestart: Boolean,
    onConnectAfterRestart: (Boolean) -> Unit,
    runsInBackground: Boolean?,
    onRunInBackground: () -> Unit,
    onOpen: (Destination) -> Unit,
    onSheet: (SettingsSheet) -> Unit,
    onAddTile: (() -> Unit)?,
) {
    val lanProxy = settings.mode.usesProxy
    val count = 5 + listOfNotNull(runsInBackground, onAddTile).size + if (lanProxy) 2 else 0
    var row = 0
    LinkRow(
        title = stringResource(remember(settings) { settings.bridgeChoice }.title),
        onClick = { onOpen(Destination.BRIDGE) },
        position = RowPosition(row++, count),
        label = stringResource(R.string.settings_bridge),
    )
    LinkRow(
        title = settings.exitCountry?.let { countryName(it, textLocale()) }
            ?: stringResource(R.string.exit_any),
        onClick = { onOpen(Destination.EXIT) },
        position = RowPosition(row++, count),
        label = stringResource(R.string.settings_exit),
    )
    LinkRow(
        title = stringResource(settings.mode.title),
        onClick = { onSheet(SettingsSheet.MODE) },
        position = RowPosition(row++, count),
        label = stringResource(R.string.settings_mode),
        hint = stringResource(settings.mode.hint, settings.proxySocksPort, settings.proxyHttpPort),
    )
    SwitchRow(
        title = stringResource(R.string.settings_boot),
        checked = connectsAfterRestart,
        onCheckedChange = onConnectAfterRestart,
        position = RowPosition(row++, count),
        hint = stringResource(R.string.settings_boot_hint),
    )
    if (lanProxy) {
        SwitchRow(
            title = stringResource(R.string.settings_proxy_lan),
            checked = settings.allowLanProxy,
            onCheckedChange = { on -> onChange { it.copy(allowLanProxy = on) } },
            position = RowPosition(row++, count),
            hint = stringResource(R.string.settings_proxy_lan_hint),
        )
        LinkRow(
            title = stringResource(R.string.settings_proxy_ports_value, settings.proxySocksPort, settings.proxyHttpPort),
            onClick = { onSheet(SettingsSheet.PORTS) },
            position = RowPosition(row++, count),
            label = stringResource(R.string.settings_proxy_ports),
            hint = stringResource(R.string.settings_proxy_ports_hint),
        )
    }
    if (runsInBackground != null) {
        LinkRow(
            title = stringResource(R.string.settings_background),
            onClick = onRunInBackground,
            position = RowPosition(row++, count),
            hint = stringResource(
                if (runsInBackground) R.string.settings_background_allowed else R.string.settings_background_hint,
            ),
        )
    }
    if (onAddTile != null) {
        LinkRow(
            title = stringResource(R.string.settings_tile),
            onClick = onAddTile,
            position = RowPosition(row++, count),
            hint = stringResource(R.string.settings_tile_hint),
        )
    }
    LinkRow(
        title = stringResource(R.string.settings_reset),
        onClick = { onSheet(SettingsSheet.RESET) },
        position = RowPosition(row, count),
        hint = stringResource(R.string.settings_reset_hint),
    )
}

@Composable
private fun PrivacyRows(settings: Settings, onChange: ChangeSettings, onOpen: (Destination) -> Unit) {
    LinkRow(
        title = stringResource(R.string.settings_always_on),
        onClick = { onOpen(Destination.ALWAYS_ON) },
        position = RowPosition(0, 4),
        hint = stringResource(R.string.settings_always_on_hint),
    )
    SwitchRow(
        title = stringResource(R.string.settings_block),
        checked = settings.blockWhileConnecting,
        onCheckedChange = { on -> onChange { it.copy(blockWhileConnecting = on) } },
        position = RowPosition(1, 4),
        hint = stringResource(R.string.settings_block_hint),
    )
    SwitchRow(
        title = stringResource(R.string.settings_lan),
        checked = settings.allowLan,
        onCheckedChange = { on -> onChange { it.copy(allowLan = on) } },
        position = RowPosition(2, 4),
        hint = stringResource(R.string.settings_lan_hint),
    )
    LinkRow(
        title = stringResource(R.string.hide_title),
        onClick = { onOpen(Destination.HIDE) },
        position = RowPosition(3, 4),
        hint = stringResource(R.string.hide_hint),
    )
}

@Composable
private fun LookRows(settings: Settings, onChange: ChangeSettings, language: String?, onSheet: (SettingsSheet) -> Unit) {
    val count = if (systemColoursAvailable) 3 else 2
    LinkRow(
        title = stringResource(settings.theme.title),
        onClick = { onSheet(SettingsSheet.THEME) },
        position = RowPosition(0, count),
        label = stringResource(R.string.settings_theme),
    )
    if (systemColoursAvailable) {
        SwitchRow(
            title = stringResource(R.string.settings_colours),
            checked = settings.dynamicColour,
            onCheckedChange = { on -> onChange { it.copy(dynamicColour = on) } },
            position = RowPosition(1, count),
            hint = stringResource(R.string.settings_colours_hint),
        )
    }
    LinkRow(
        title = language?.let(::languageName) ?: stringResource(R.string.settings_language_system),
        onClick = { onSheet(SettingsSheet.LANGUAGE) },
        position = RowPosition(count - 1, count),
        label = stringResource(R.string.settings_language),
    )
}

@get:StringRes
internal val ThemeSetting.title: Int
    get() = when (this) {
        ThemeSetting.SYSTEM -> R.string.settings_theme_system
        ThemeSetting.LIGHT -> R.string.settings_theme_light
        ThemeSetting.DARK -> R.string.settings_theme_dark
    }

/** The name and the one-line explanation of a connection mode, shown on the Mode row. */
@get:StringRes
internal val ConnectionMode.title: Int
    get() = when (this) {
        ConnectionMode.VPN -> R.string.mode_vpn
        ConnectionMode.PROXY -> R.string.mode_proxy
        ConnectionMode.VPN_AND_PROXY -> R.string.mode_vpn_proxy
    }

@get:StringRes
internal val ConnectionMode.hint: Int
    get() = when (this) {
        ConnectionMode.VPN -> R.string.mode_vpn_hint
        ConnectionMode.PROXY -> R.string.mode_proxy_hint
        ConnectionMode.VPN_AND_PROXY -> R.string.mode_vpn_proxy_hint
    }

@Preview(heightDp = 1200)
@Preview(heightDp = 2200, fontScale = 2f, locale = "fa")
@Composable
private fun SettingsListPreview() = OnionHopTheme {
    ScreenFrame("Settings") {
        SettingsList(Settings(exitCountry = "se"), {}, false, {}, false, {}, null, {}, {}, {}, it)
    }
}
