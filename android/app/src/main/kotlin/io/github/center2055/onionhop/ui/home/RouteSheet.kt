package io.github.center2055.onionhop.ui.home

import android.content.ClipData
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.IntrinsicSize
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.platform.LocalClipboard
import androidx.compose.ui.platform.toClipEntry
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import io.github.center2055.onionhop.ConnectionState
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.label
import io.github.center2055.onionhop.ui.components.QuietButton
import io.github.center2055.onionhop.ui.components.SheetFrame
import io.github.center2055.onionhop.ui.leftToRight
import io.github.center2055.onionhop.ui.theme.OnionHopTheme
import io.github.center2055.onionhop.ui.theme.Spacing
import io.github.center2055.onionhop.ui.theme.withEvenDigits
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

private const val COPIED_MILLIS = 2_000L

/** The relays between this phone and the internet, how much went that way, and New identity. */
@Composable
internal fun RouteSheet(
    connection: ConnectionState.Connected,
    route: List<RouteStep>,
    traffic: () -> TrafficNow,
    canRenew: Boolean,
    onNewIdentity: () -> Unit,
    onDismiss: () -> Unit,
) = SheetFrame(stringResource(R.string.home_route), onDismiss) {
    RouteDetails(connection, route, traffic, canRenew, onNewIdentity)
}

@Composable
internal fun ColumnScope.RouteDetails(
    connection: ConnectionState.Connected,
    route: List<RouteStep>,
    traffic: () -> TrafficNow,
    canRenew: Boolean,
    onNewIdentity: () -> Unit,
) {
    RouteLine(route, connection.transport)
    QuietLine(stringResource(R.string.home_route_hint))
    connection.exit?.let { Address(it.ip) }
    Column {
        QuietLine(connectedFor(connection.sinceElapsedRealtime))
        TrafficTotal(traffic())
    }
    QuietButton(stringResource(R.string.home_new_identity), onNewIdentity, Modifier.fillMaxWidth(), enabled = canRenew)
    QuietLine(stringResource(R.string.home_new_identity_hint))
}

@Composable
private fun RouteLine(route: List<RouteStep>, transport: Transport) = Column {
    Stop(stringResource(R.string.home_route_phone), role = null, isFirst = true)
    if (route.isEmpty()) Stop(stringResource(R.string.home_route_none), role = null)
    route.forEach { step ->
        val isBridge = step.role == RouteStep.Role.BRIDGE
        val place = if (isBridge) stringResource(transport.label) else countryText(step.country)
        Stop(place, stringResource(step.role.label))
    }
    Stop(stringResource(R.string.home_route_internet), role = null, isLast = true)
}

/** One place on the way, on a line that joins it to the places before and after it. */
@Composable
private fun Stop(place: String, role: String?, isFirst: Boolean = false, isLast: Boolean = false) = Row(
    Modifier.fillMaxWidth().height(IntrinsicSize.Min).semantics(mergeDescendants = true) {},
    horizontalArrangement = Arrangement.spacedBy(Spacing.l),
    verticalAlignment = Alignment.CenterVertically,
) {
    val color = OnionHopTheme.colors.sprout
    Canvas(Modifier.width(Spacing.l).fillMaxHeight()) {
        val top = if (isFirst) center.y else 0f
        val bottom = if (isLast) center.y else size.height
        drawLine(color, Offset(center.x, top), Offset(center.x, bottom), strokeWidth = 3.dp.toPx())
        drawCircle(color, radius = 6.dp.toPx())
    }
    Text(
        place,
        Modifier.weight(1f).padding(vertical = Spacing.s),
        style = MaterialTheme.typography.bodyLarge,
    )
    if (role != null) QuietLine(role)
}

@Composable
private fun Address(ip: String) {
    val clipboard = LocalClipboard.current
    val scope = rememberCoroutineScope()
    val label = stringResource(R.string.home_address)
    var isCopied by remember(ip) { mutableStateOf(false) }
    Column(verticalArrangement = Arrangement.spacedBy(Spacing.xs)) {
        QuietLine(label)
        Text(leftToRight(ip), style = MaterialTheme.typography.titleMedium.withEvenDigits)
        QuietButton(
            stringResource(if (isCopied) R.string.home_address_copied else R.string.home_address_copy),
            onClick = {
                scope.launch {
                    clipboard.setClipEntry(ClipData.newPlainText(label, ip).toClipEntry())
                    isCopied = true
                    delay(COPIED_MILLIS)
                    isCopied = false
                }
            },
        )
    }
}

@Composable
internal fun QuietLine(text: String, modifier: Modifier = Modifier) = Text(
    text,
    modifier,
    color = MaterialTheme.colorScheme.onSurfaceVariant,
    style = MaterialTheme.typography.bodyMedium,
)
