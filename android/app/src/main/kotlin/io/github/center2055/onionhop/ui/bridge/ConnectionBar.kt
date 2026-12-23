package io.github.center2055.onionhop.ui.bridge

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.tooling.preview.Preview
import io.github.center2055.onionhop.AppScope
import io.github.center2055.onionhop.ConnectionState
import io.github.center2055.onionhop.FailReason
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.settings.chosenBridgeLine
import io.github.center2055.onionhop.ui.components.QuietButton
import io.github.center2055.onionhop.ui.components.rememberFirstTapOnly
import io.github.center2055.onionhop.ui.home.HomeButton
import io.github.center2055.onionhop.ui.home.homeUi
import io.github.center2055.onionhop.ui.home.percentText
import io.github.center2055.onionhop.ui.theme.OnionHopTheme
import io.github.center2055.onionhop.ui.theme.Spacing

/** The connection in one line, so that people can try their bridges one after the other without going to Home. */
@Composable
internal fun ConnectionBar(
    connection: ConnectionState,
    settings: Settings,
    onConnect: () -> Unit,
    onDisconnect: () -> Unit,
) = FlowRow(
    Modifier.fillMaxWidth(),
    horizontalArrangement = Arrangement.SpaceBetween,
    itemVerticalAlignment = Alignment.CenterVertically,
) {
    // Its title and button depend neither on the apps nor on Android's lockdown.
    val home = homeUi(connection, settings, AppScope.All, lockdown = false)
    val firstTapOnly = rememberFirstTapOnly()
    val state = stringResource(if (connection.chosenBridgeFailed(settings)) R.string.own_bridges_failed else home.title)
    Text(
        home.percent?.let { stringResource(R.string.home_progress, state, percentText(it)) } ?: state,
        // Without the percentage, which changes all the time.
        Modifier.clearAndSetSemantics {
            liveRegion = LiveRegionMode.Polite
            contentDescription = state
        },
        style = MaterialTheme.typography.bodyMedium,
    )
    QuietButton(
        stringResource(home.button.label),
        onClick = {
            firstTapOnly {
                when (home.button) {
                    HomeButton.CONNECT, HomeButton.CONTINUE, HomeButton.TRY_AGAIN -> onConnect()
                    HomeButton.CANCEL, HomeButton.DISCONNECT -> onDisconnect()
                    HomeButton.DISCONNECTING -> Unit
                }
            }
        },
        enabled = home.button != HomeButton.DISCONNECTING,
    )
}

private fun ConnectionState.chosenBridgeFailed(settings: Settings): Boolean =
    this is ConnectionState.Failed && reason == FailReason.NOTHING_GOT_THROUGH && settings.chosenBridgeLine() != null

@Preview
@Preview(fontScale = 2f, locale = "fa")
@Composable
private fun ConnectionBarPreview() = OnionHopTheme { ConnectionBar(ConnectionState.Off, Settings(), {}, {}) }
