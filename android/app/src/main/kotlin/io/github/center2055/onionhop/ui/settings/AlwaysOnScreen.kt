package io.github.center2055.onionhop.ui.settings

import android.content.Intent
import android.provider.Settings.ACTION_VPN_SETTINGS
import androidx.annotation.StringRes
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.tooling.preview.Preview
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.textLocale
import io.github.center2055.onionhop.ui.components.Intro
import io.github.center2055.onionhop.ui.components.MainButton
import io.github.center2055.onionhop.ui.components.ScreenFrame
import io.github.center2055.onionhop.ui.components.SectionHeader
import io.github.center2055.onionhop.ui.theme.OnionHopTheme
import io.github.center2055.onionhop.ui.theme.Spacing
import io.github.center2055.onionhop.ui.tryToOpen
import java.text.NumberFormat
import kotlinx.coroutines.launch

/** Only the user can turn this on, in Android's settings. */
@Composable
fun AlwaysOnScreen(onBack: () -> Unit) {
    val context = LocalContext.current
    val snackbar = remember { SnackbarHostState() }
    val scope = rememberCoroutineScope()
    val missing = stringResource(R.string.always_on_missing)
    AlwaysOnGuide(
        onOpenSettings = {
            if (!context.tryToOpen(Intent(ACTION_VPN_SETTINGS))) scope.launch { snackbar.showSnackbar(missing) }
        },
        onBack = onBack,
        snackbar = snackbar,
    )
}

@Composable
private fun AlwaysOnGuide(onOpenSettings: () -> Unit, onBack: () -> Unit, snackbar: SnackbarHostState) =
    ScreenFrame(stringResource(R.string.always_on_title), onBack = onBack, snackbar = snackbar) { padding ->
        Column(
            Modifier.verticalScroll(rememberScrollState()).padding(padding),
            horizontalAlignment = Alignment.CenterHorizontally,
        ) {
            Intro(stringResource(R.string.always_on_intro))
            Step(1, R.string.always_on_step_connect)
            Step(2, R.string.always_on_step_open)
            Step(3, R.string.always_on_step_switches)
            MainButton(
                stringResource(R.string.always_on_open),
                onOpenSettings,
                Modifier.padding(horizontal = Spacing.s, vertical = Spacing.l),
            )
            SectionHeader(stringResource(R.string.always_on_notes), Modifier.align(Alignment.Start))
            Intro(stringResource(R.string.always_on_note_offline))
            Intro(stringResource(R.string.always_on_note_apps))
            Intro(stringResource(R.string.always_on_note_android))
            Intro(stringResource(R.string.apps_other_profiles))
        }
    }

@Composable
private fun ColumnScope.Step(number: Int, @StringRes text: Int) = Row(
    Modifier.align(Alignment.Start).padding(horizontal = Spacing.l, vertical = Spacing.s).semantics(mergeDescendants = true) {},
    horizontalArrangement = Arrangement.spacedBy(Spacing.l),
) {
    val digits = NumberFormat.getIntegerInstance(textLocale())
    Text(digits.format(number), color = MaterialTheme.colorScheme.primary, style = MaterialTheme.typography.titleMedium)
    Text(stringResource(text), style = MaterialTheme.typography.bodyLarge)
}

@Preview
@Preview(heightDp = 1600, fontScale = 2f, locale = "fa")
@Composable
private fun AlwaysOnPreview() = OnionHopTheme { AlwaysOnGuide({}, {}, remember { SnackbarHostState() }) }
