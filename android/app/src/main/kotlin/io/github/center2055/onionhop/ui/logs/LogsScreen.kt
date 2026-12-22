package io.github.center2055.onionhop.ui.logs

import androidx.compose.runtime.Composable
import androidx.compose.ui.res.stringResource
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.log.LogBook
import io.github.center2055.onionhop.ui.components.ScreenFrame

@Composable
fun LogsScreen(logBook: LogBook, onBack: () -> Unit) = ScreenFrame(stringResource(R.string.logs_title), onBack = onBack) {}
