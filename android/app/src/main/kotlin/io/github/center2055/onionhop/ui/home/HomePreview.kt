package io.github.center2055.onionhop.ui.home

import android.content.res.Configuration
import androidx.compose.runtime.Composable
import androidx.compose.ui.tooling.preview.Preview
import androidx.compose.ui.tooling.preview.PreviewParameter
import androidx.compose.ui.tooling.preview.PreviewParameterProvider
import io.github.center2055.onionhop.AppScope
import io.github.center2055.onionhop.AttemptFailure
import io.github.center2055.onionhop.ConnectionState
import io.github.center2055.onionhop.ExitInfo
import io.github.center2055.onionhop.FailReason
import io.github.center2055.onionhop.core.Bootstrap
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.ui.theme.OnionHopTheme

private val connected =
    ConnectionState.Connected(0, Transport.SNOWFLAKE, ExitInfo("203.0.113.7", "se"), AppScope.All)

private class States : PreviewParameterProvider<ConnectionState> {
    override val values = sequenceOf(
        ConnectionState.Off,
        ConnectionState.Connecting(
            Transport.SNOWFLAKE, 2, 4, Bootstrap(46, "loading_descriptors"),
            AttemptFailure(Transport.WEBTUNNEL, 5), holdsTraffic = false,
        ),
        ConnectionState.Checking(Transport.SNOWFLAKE, holdsTraffic = false),
        connected,
        ConnectionState.Reconnecting(Transport.SNOWFLAKE, Bootstrap(30, "loading_status")),
        ConnectionState.NoInternet(holdsTraffic = false),
        ConnectionState.Failed(FailReason.NOTHING_GOT_THROUGH, 46, Transport.SNOWFLAKE, 4, holdsTraffic = true),
        ConnectionState.Failed(FailReason.WRONG_CLOCK, 10, Transport.DIRECT, 1, holdsTraffic = false),
    )
}

@Preview(name = "Every state", widthDp = 360, heightDp = 720)
@Composable
private fun StatesPreview(@PreviewParameter(States::class) state: ConnectionState) = Home(state)

@Preview(name = "Short", widthDp = 360, heightDp = 552, locale = "de")
@Preview(name = "Dark", widthDp = 360, heightDp = 720, uiMode = Configuration.UI_MODE_NIGHT_YES)
@Preview(name = "Large text", widthDp = 360, heightDp = 1200, fontScale = 2f)
@Preview(name = "Right to left", widthDp = 360, heightDp = 720, locale = "fa")
@Preview(name = "On its side", widthDp = 720, heightDp = 340)
@Preview(name = "Emulator window", widthDp = 1042, heightDp = 600)
@Composable
private fun ConnectedPreview() = Home(connected)

@Composable
private fun Home(state: ConnectionState) = OnionHopTheme {
    HomeContent(
        ui = homeUi(state, Settings(), AppScope.All, lockdown = false),
        usual = usualUi(Settings(), AppScope.All),
        route = listOf("de", "fr", "se").zip(
            listOf(RouteStep.Role.FIRST, RouteStep.Role.MIDDLE, RouteStep.Role.EXIT),
        ) { country, role -> RouteStep(role, country) },
        onButton = {},
        onDisconnect = {},
        onRow = {},
    )
}
