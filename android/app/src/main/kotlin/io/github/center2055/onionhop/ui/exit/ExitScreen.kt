package io.github.center2055.onionhop.ui.exit

import androidx.compose.runtime.Composable
import androidx.compose.ui.res.stringResource
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.settings.ChangeSettings
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.ui.components.ScreenFrame

@Composable
fun ExitScreen(settings: Settings, onChange: ChangeSettings, onBack: () -> Unit) = ScreenFrame(stringResource(R.string.exit_title), onBack = onBack) {}
