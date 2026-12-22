package io.github.center2055.onionhop.ui.bridge

import androidx.compose.runtime.Composable
import androidx.compose.ui.res.stringResource
import io.github.center2055.onionhop.ConnectionState
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.settings.ChangeSettings
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.ui.ConnectionActions
import io.github.center2055.onionhop.ui.Destination
import io.github.center2055.onionhop.ui.components.ScreenFrame

@Composable
fun BridgeScreen(
    connection: ConnectionState,
    actions: ConnectionActions,
    settings: Settings,
    onChange: ChangeSettings,
    onOpen: (Destination) -> Unit,
    onBack: () -> Unit,
) = ScreenFrame(stringResource(R.string.bridge_title), onBack = onBack) {}
