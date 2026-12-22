package io.github.center2055.onionhop.ui.apps

import androidx.compose.runtime.Composable
import androidx.compose.ui.res.stringResource
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.settings.ChangeSettings
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.ui.components.ScreenFrame

@Composable
fun AppsScreen(settings: Settings, onChange: ChangeSettings) = ScreenFrame(stringResource(R.string.apps_title)) {}
