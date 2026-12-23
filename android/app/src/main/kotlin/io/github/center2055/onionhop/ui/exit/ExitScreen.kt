package io.github.center2055.onionhop.ui.exit

import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.ui.platform.LocalResources
import androidx.compose.ui.res.stringResource
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.settings.ChangeSettings
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.ui.components.ScreenFrame
import io.github.center2055.onionhop.ui.country.CountryList
import io.github.center2055.onionhop.ui.country.NoCountry
import io.github.center2055.onionhop.ui.country.rememberCountries

/** Counts at once, also while connected. */
@Composable
fun ExitScreen(settings: Settings, onChange: ChangeSettings, onBack: () -> Unit) =
    ScreenFrame(stringResource(R.string.exit_title), onBack = onBack) { padding ->
        val assets = LocalResources.current.assets
        val exits by produceState<Map<String, Int>?>(null) { value = loadExitCountries(assets) }
        // It stays in the list, even if it has no exits any more.
        val chosenBefore = remember { settings.exitCountry }
        CountryList(
            intro = stringResource(R.string.exit_intro),
            noCountry = NoCountry(stringResource(R.string.exit_any), stringResource(R.string.exit_any_hint)),
            countries = rememberCountries(exits?.let { it.keys + setOfNotNull(chosenBefore) }),
            selected = settings.exitCountry,
            onSelect = { code -> onChange { it.copy(exitCountry = code) } },
            padding = padding,
            hint = { if ((exits?.get(it.code) ?: 0) < FEW_EXITS) stringResource(R.string.exit_few) else null },
        )
    }
