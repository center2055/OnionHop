package io.github.center2055.onionhop.ui.about

import androidx.compose.runtime.Composable
import androidx.compose.ui.res.stringResource
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.ui.components.ScreenFrame

@Composable
fun LicencesScreen(onBack: () -> Unit) = ScreenFrame(stringResource(R.string.licences_title), onBack = onBack) {}
