package io.github.center2055.onionhop.ui.about

import androidx.compose.runtime.Composable
import androidx.compose.ui.res.stringResource
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.ui.Destination
import io.github.center2055.onionhop.ui.components.ScreenFrame

@Composable
fun AboutScreen(onOpen: (Destination) -> Unit, onBack: () -> Unit) = ScreenFrame(stringResource(R.string.about_title), onBack = onBack) {}
