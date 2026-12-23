package io.github.center2055.onionhop.ui

import androidx.compose.runtime.Composable
import io.github.center2055.onionhop.ConnectionState
import io.github.center2055.onionhop.log.LogBook
import io.github.center2055.onionhop.settings.ChangeSettings
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.ui.about.AboutScreen
import io.github.center2055.onionhop.ui.about.LicencesScreen
import io.github.center2055.onionhop.ui.apps.AppsScreen
import io.github.center2055.onionhop.ui.bridge.BridgeScreen
import io.github.center2055.onionhop.ui.bridge.OwnBridgesScreen
import io.github.center2055.onionhop.ui.country.CountryScreen
import io.github.center2055.onionhop.ui.exit.ExitScreen
import io.github.center2055.onionhop.ui.home.HomeScreen
import io.github.center2055.onionhop.ui.logs.LogsScreen
import io.github.center2055.onionhop.ui.settings.AlwaysOnScreen
import io.github.center2055.onionhop.ui.settings.HideScreen
import io.github.center2055.onionhop.ui.settings.SettingsScreen

/**
 * The whole app: gives every destination its screen. With [lockdown] Android blocks everything outside the VPN, and with
 * [needsReconnect] the connection still uses another bridge than the settings say.
 */
@Composable
fun OnionHopScreens(
    connection: ConnectionState,
    lockdown: Boolean,
    needsReconnect: Boolean,
    actions: ConnectionActions,
    settings: Settings,
    onChange: ChangeSettings,
    logBook: LogBook,
) = AppShell { destination, navigator ->
    val onOpen = navigator::open
    val onBack = navigator::back
    when (destination) {
        Destination.HOME -> HomeScreen(connection, lockdown, needsReconnect, actions, settings, onChange, onOpen)
        Destination.APPS -> AppsScreen(settings, lockdown, onChange)
        Destination.SETTINGS -> SettingsScreen(settings, onChange, onOpen)
        Destination.BRIDGE -> BridgeScreen(needsReconnect, actions, settings, onChange, onOpen, onBack)
        Destination.OWN_BRIDGES -> OwnBridgesScreen(needsReconnect, actions, settings, onChange, onBack)
        Destination.COUNTRY -> CountryScreen(settings, onChange, onBack)
        Destination.EXIT -> ExitScreen(settings, onChange, onBack)
        Destination.ALWAYS_ON -> AlwaysOnScreen(onBack)
        Destination.HIDE -> HideScreen(settings, onChange, onBack)
        Destination.LOGS -> LogsScreen(logBook, onBack)
        Destination.ABOUT -> AboutScreen(onOpen, onBack)
        Destination.LICENCES -> LicencesScreen(onBack)
    }
}
