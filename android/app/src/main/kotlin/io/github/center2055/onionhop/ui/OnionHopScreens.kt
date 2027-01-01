package io.github.center2055.onionhop.ui

import androidx.compose.runtime.Composable
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import io.github.center2055.onionhop.ConnectionState
import io.github.center2055.onionhop.connect.UpdateStatus
import io.github.center2055.onionhop.log.LogBook
import io.github.center2055.onionhop.settings.ChangeSettings
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.ui.about.AboutScreen
import io.github.center2055.onionhop.ui.about.LicencesScreen
import io.github.center2055.onionhop.ui.apps.AppsScreen
import io.github.center2055.onionhop.ui.bridge.BridgeScreen
import io.github.center2055.onionhop.ui.bridge.OwnBridgesScreen
import io.github.center2055.onionhop.ui.bridge.ScanScreen
import io.github.center2055.onionhop.ui.country.CountryScreen
import io.github.center2055.onionhop.ui.exit.ExitScreen
import io.github.center2055.onionhop.ui.home.HomeScreen
import io.github.center2055.onionhop.ui.home.Notices
import io.github.center2055.onionhop.ui.logs.LogsScreen
import io.github.center2055.onionhop.ui.settings.AlwaysOnScreen
import io.github.center2055.onionhop.ui.settings.HideScreen
import io.github.center2055.onionhop.ui.settings.SettingsScreen
import kotlinx.coroutines.flow.StateFlow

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
    notices: Notices,
    torVersion: StateFlow<String?>,
    updateStatus: StateFlow<UpdateStatus>?,
    onCheckForUpdates: () -> Unit,
) = AppShell(showApps = appsTabAvailable(connection, settings)) { destination, navigator ->
    val onOpen = navigator::open
    val onBack = navigator::back
    when (destination) {
        Destination.HOME -> HomeScreen(connection, lockdown, needsReconnect, actions, settings, onChange, onOpen, notices)
        Destination.APPS -> AppsScreen(settings, lockdown, onChange)
        Destination.SETTINGS -> SettingsScreen(settings, onChange, onOpen)
        Destination.BRIDGE -> BridgeScreen(needsReconnect, actions, settings, onChange, onOpen, onBack)
        Destination.OWN_BRIDGES ->
            OwnBridgesScreen(connection, lockdown, needsReconnect, actions, settings, onChange, onOpen, onBack)
        Destination.SCAN -> ScanScreen(needsReconnect, actions, settings, onChange, onBack)
        Destination.COUNTRY -> CountryScreen(settings, onChange, onBack)
        Destination.EXIT -> ExitScreen(settings, onChange, onBack)
        Destination.ALWAYS_ON -> AlwaysOnScreen(onBack)
        Destination.HIDE -> HideScreen(settings, onChange, onBack)
        Destination.LOGS -> LogsScreen(logBook, onBack)
        Destination.ABOUT -> AboutScreen(
            torVersion.collectAsStateWithLifecycle().value, onOpen, onBack,
            notices.newVersion, updateStatus?.collectAsStateWithLifecycle()?.value, onCheckForUpdates,
        )
        Destination.LICENCES -> LicencesScreen(onBack)
    }
}

/**
 * Whether choosing apps for the VPN can mean anything right now.
 *
 * A live connection tells what it is doing, which may differ from the settings until the next reconnect. Without one,
 * the chosen mode decides.
 */
internal fun appsTabAvailable(connection: ConnectionState, settings: Settings): Boolean = when (connection) {
    is ConnectionState.Connected -> connection.mode.usesVpn
    is ConnectionState.Reconnecting -> connection.mode.usesVpn
    else -> settings.mode.usesVpn
}
