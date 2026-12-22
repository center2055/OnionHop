package io.github.center2055.onionhop.ui.country

import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.res.stringResource
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.settings.ChangeSettings
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.ui.components.ScreenFrame
import java.util.Locale

/** Where the user is, for people whose phone gives Smart Connect the wrong idea. */
@Composable
fun CountryScreen(settings: Settings, onChange: ChangeSettings, onBack: () -> Unit) =
    ScreenFrame(stringResource(R.string.country_title), onBack = onBack) { padding ->
        CountryList(
            intro = stringResource(R.string.country_intro),
            noCountry = NoCountry(stringResource(R.string.country_automatic), stringResource(R.string.country_automatic_hint)),
            countries = rememberCountries(remember { Locale.getISOCountries().toSet() }),
            selected = settings.country,
            onSelect = { code -> onChange { it.copy(country = code) } },
            padding = padding,
        )
    }
