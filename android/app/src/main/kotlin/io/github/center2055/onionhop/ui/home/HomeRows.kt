package io.github.center2055.onionhop.ui.home

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.IntrinsicSize
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.core.update.LatestVersion
import io.github.center2055.onionhop.countryName
import io.github.center2055.onionhop.textLocale
import io.github.center2055.onionhop.ui.components.LinkRow
import io.github.center2055.onionhop.ui.components.OfferRow
import io.github.center2055.onionhop.ui.components.RowGap
import io.github.center2055.onionhop.ui.components.RowPosition
import io.github.center2055.onionhop.ui.leftToRight
import io.github.center2055.onionhop.ui.theme.Spacing

/** From here on two tiles beside each other are too narrow for their words. */
private const val LARGE_TEXT = 1.3f
private val TwoTilesWidth = 300.dp

/** [route] is empty as long as Tor has none. The bridge and the exit share a line if they fit. */
@Composable
internal fun HomeRows(
    rows: List<HomeRow>,
    route: List<RouteStep>,
    onOpen: (HomeRow) -> Unit,
    onDismiss: (HomeRow) -> Unit,
) = BoxWithConstraints(Modifier.widthIn(max = ColumnWidth).padding(horizontal = Spacing.cardMargin)) {
    val lines = homeLines(rows, canShare = maxWidth >= TwoTilesWidth && LocalDensity.current.fontScale < LARGE_TEXT)
    Column(verticalArrangement = Arrangement.spacedBy(RowGap)) {
        lines.forEachIndexed { index, line ->
            if (line.size == 1) {
                HomeLine(line.single(), route, onOpen, onDismiss, RowPosition(index, lines.size))
            } else {
                Row(
                    Modifier.fillMaxWidth().height(IntrinsicSize.Max),
                    horizontalArrangement = Arrangement.spacedBy(RowGap),
                ) {
                    line.forEachIndexed { place, row ->
                        val side = if (place == 0) RowPosition.Side.START else RowPosition.Side.END
                        HomeLine(
                            row, route, onOpen, onDismiss, RowPosition(index, lines.size, side),
                            Modifier.weight(1f).fillMaxHeight(),
                        )
                    }
                }
            }
        }
    }
}

/** The rows of each line. */
internal fun homeLines(rows: List<HomeRow>, canShare: Boolean): List<List<HomeRow>> =
    rows.fold(emptyList()) { lines, row ->
        val last = lines.lastOrNull()
        if (canShare && row.isTile && last?.singleOrNull()?.isTile == true) {
            lines.dropLast(1) + listOf(last + row)
        } else {
            lines + listOf(listOf(row))
        }
    }

private val HomeRow.isTile: Boolean get() = this is HomeRow.Bridge || this is HomeRow.Exit || this is HomeRow.ExitChoice

@Composable
private fun HomeLine(
    row: HomeRow,
    route: List<RouteStep>,
    onOpen: (HomeRow) -> Unit,
    onDismiss: (HomeRow) -> Unit,
    position: RowPosition,
    modifier: Modifier = Modifier,
) {
    val onClick = { onOpen(row) }
    // The sheet shows all of the route and of the address. More lines would push the others away when they come.
    val isCut = LocalDensity.current.fontScale < LARGE_TEXT
    when (row) {
        HomeRow.Route -> LinkRow(
            routeText(route), onClick, position, modifier,
            label = stringResource(R.string.home_route), isOneLine = isCut,
        )
        is HomeRow.ExitChoice -> LinkRow(
            row.country?.let { countryText(it) } ?: stringResource(R.string.home_exit_any), onClick, position, modifier,
            label = stringResource(R.string.home_exit),
            hint = if (row.lookingUp) stringResource(R.string.home_exit_looking_up) else null,
        )
        is HomeRow.Exit -> LinkRow(
            countryText(row.exit.countryCode), onClick, position, modifier,
            label = stringResource(R.string.home_exit), hint = leftToRight(row.exit.ip), isHintOneLine = isCut,
        )
        is HomeRow.Bridge -> LinkRow(
            row.value.read(), onClick, position, modifier,
            label = stringResource(R.string.home_bridge),
            hint = if (row.needsReconnect) stringResource(R.string.bridge_reconnect) else null,
        )
        is HomeRow.BrowserCheck -> LinkRow(
            stringResource(R.string.home_check), onClick, position, modifier,
            hint = stringResource(if (row.allApps) R.string.home_check_hint else R.string.home_check_hint_some),
        )
        HomeRow.TileOffer -> OfferRow(
            stringResource(R.string.settings_tile), onClick,
            dismissLabel = stringResource(R.string.home_tile_dismiss), { onDismiss(row) }, position, modifier,
        )
        HomeRow.Background -> LinkRow(
            stringResource(R.string.settings_background), onClick, position, modifier,
            hint = stringResource(R.string.settings_background_hint),
        )
        is HomeRow.NewVersion -> OfferRow(
            newVersionText(row.version), onClick,
            dismissLabel = stringResource(R.string.home_new_version_dismiss), { onDismiss(row) }, position, modifier,
            hint = stringResource(R.string.home_new_version_hint),
        )
        is HomeRow.Step ->
            LinkRow(stringResource(row.step.title), onClick, position, modifier, hint = stringResource(row.step.hint))
    }
}

@Composable
internal fun newVersionText(version: LatestVersion): String =
    stringResource(R.string.home_new_version, leftToRight(version.versionName))

/** The countries of the relays, such as "Germany, France, Sweden". */
@Composable
private fun routeText(route: List<RouteStep>): String {
    if (route.isEmpty()) return stringResource(R.string.home_route_none)
    val places = route.map {
        if (it.role == RouteStep.Role.BRIDGE) stringResource(it.role.label) else countryText(it.country)
    }
    return places.joinToString(stringResource(R.string.home_route_separator))
}

@Composable
internal fun countryText(code: String?): String =
    code?.let { countryName(it, textLocale()) } ?: stringResource(R.string.home_country_unknown)
