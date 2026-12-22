package io.github.center2055.onionhop.ui.settings

import androidx.compose.runtime.Composable
import androidx.compose.ui.res.stringResource
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.settings.ChangeSettings
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.ui.Destination
import io.github.center2055.onionhop.ui.components.ScreenFrame

@Composable
fun SettingsScreen(settings: Settings, onChange: ChangeSettings, onOpen: (Destination) -> Unit) = ScreenFrame(stringResource(R.string.settings_title)) {}
