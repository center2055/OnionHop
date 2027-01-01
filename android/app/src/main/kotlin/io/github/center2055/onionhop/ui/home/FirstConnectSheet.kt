package io.github.center2055.onionhop.ui.home

import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.res.stringResource
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.ui.components.LinkRow
import io.github.center2055.onionhop.ui.components.MainButton
import io.github.center2055.onionhop.ui.components.RowPosition
import io.github.center2055.onionhop.ui.components.SheetFrame

/**
 * Before the very first connect: what Tor does, what it does not do, and what Android will ask. [country] is where the
 * phone seems to be. Nobody has to choose one. [settings] decides the wording: without a VPN (Proxy mode) Android asks
 * nothing, apps are not captured and the text says so.
 */
@Composable
internal fun FirstConnectSheet(
    country: String?,
    settings: Settings,
    onChooseCountry: () -> Unit,
    onContinue: () -> Unit,
    onDismiss: () -> Unit,
) = SheetFrame(stringResource(R.string.home_first_title), onDismiss) {
    FirstConnectDetails(country, settings, onChooseCountry, onContinue)
}

@Composable
internal fun ColumnScope.FirstConnectDetails(
    country: String?,
    settings: Settings,
    onChooseCountry: () -> Unit,
    onContinue: () -> Unit,
) {
    if (settings.mode.usesVpn) {
        Paragraph(stringResource(R.string.home_first_does))
    } else {
        Paragraph(
            stringResource(R.string.home_first_does_proxy, settings.proxySocksPort, settings.proxyHttpPort),
        )
    }
    Paragraph(stringResource(R.string.home_first_does_not))
    LinkRow(
        countryText(country), onChooseCountry, RowPosition.Single,
        label = stringResource(R.string.home_country), hint = stringResource(R.string.home_country_hint),
    )
    if (settings.mode.usesVpn) {
        Paragraph(stringResource(R.string.home_first_permission))
    } else {
        Paragraph(stringResource(R.string.home_first_privacy))
    }
    MainButton(stringResource(R.string.home_continue), onContinue)
}

@Composable
private fun Paragraph(text: String) = Text(text, style = MaterialTheme.typography.bodyMedium)
