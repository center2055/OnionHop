package io.github.center2055.onionhop.ui.bridge

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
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
import io.github.center2055.onionhop.ui.home.read
import io.github.center2055.onionhop.ui.theme.OnionHopTheme
import io.github.center2055.onionhop.ui.theme.Spacing
import io.github.center2055.onionhop.vpn.AppRule

/** The connection in short, so that people can try their bridges one after the other without going to Home. */
@Composable
internal fun ConnectionBar(
    connection: ConnectionState,
    lockdown: Boolean,
    settings: Settings,
    onConnect: () -> Unit,
    onDisconnect: () -> Unit,
) = Column(Modifier.fillMaxWidth()) {
    // Here it only matters whether some apps go past Tor, not how many.
    val scope = if (settings.apps == AppRule.All) AppScope.All else AppScope.Only(1)
    val home = homeUi(connection, settings, scope, lockdown)
    val firstTapOnly = rememberFirstTapOnly()
    val title = stringResource(if (connection.chosenBridgeFailed(settings)) R.string.own_bridges_failed else home.title)
    // While the internet is blocked, people have to know it and need a way out.
    val blocked = if (home.offersDisconnect) home.notes.lastOrNull()?.read() else null
    FlowRow(
        Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        itemVerticalAlignment = Alignment.CenterVertically,
    ) {
        Text(
            home.percent?.let { stringResource(R.string.home_progress, title, percentText(it)) } ?: title,
            // Without the percentage, which changes all the time. TalkBack only announces a change of what is there already.
            Modifier.clearAndSetSemantics {
                liveRegion = LiveRegionMode.Polite
                contentDescription = listOfNotNull(title, blocked).joinToString("\n")
            },
            style = MaterialTheme.typography.bodyMedium,
        )
        FlowRow(horizontalArrangement = Arrangement.spacedBy(Spacing.s)) {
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
            if (home.offersDisconnect) {
                QuietButton(stringResource(R.string.home_disconnect), { firstTapOnly(onDisconnect) })
            }
        }
    }
    if (blocked != null) {
        Text(
            blocked,
            Modifier.padding(top = Spacing.xs).clearAndSetSemantics {}, // The title says it already.
            color = MaterialTheme.colorScheme.onSurfaceVariant,
            style = MaterialTheme.typography.bodySmall,
        )
    }
}

private fun ConnectionState.chosenBridgeFailed(settings: Settings): Boolean =
    this is ConnectionState.Failed && reason == FailReason.NOTHING_GOT_THROUGH && settings.chosenBridgeLine() != null

@Preview
@Preview(fontScale = 2f, locale = "fa")
@Composable
private fun ConnectionBarPreview() = OnionHopTheme { ConnectionBar(ConnectionState.Off, lockdown = false, Settings(), {}, {}) }
