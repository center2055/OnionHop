package io.github.center2055.onionhop.ui.home

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.core.text.BidiFormatter
import androidx.core.text.TextDirectionHeuristicsCompat
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.countryName
import io.github.center2055.onionhop.textLocale
import io.github.center2055.onionhop.ui.components.LinkRow
import io.github.center2055.onionhop.ui.components.RowGap
import io.github.center2055.onionhop.ui.components.RowPosition
import io.github.center2055.onionhop.ui.theme.Spacing

/** [route] is empty as long as Tor has none. */
@Composable
internal fun HomeRows(rows: List<HomeRow>, route: List<RouteStep>, onOpen: (HomeRow) -> Unit) = Column(
    Modifier.widthIn(max = ColumnWidth).padding(horizontal = Spacing.cardMargin),
    verticalArrangement = Arrangement.spacedBy(RowGap),
) {
    rows.forEachIndexed { index, row ->
        val position = RowPosition(index, rows.size)
        val onClick = { onOpen(row) }
        when (row) {
            HomeRow.Route -> LinkRow(routeText(route), onClick, position, label = stringResource(R.string.home_route))
            is HomeRow.ExitChoice -> LinkRow(
                row.country?.let { countryText(it) } ?: stringResource(R.string.home_exit_any), onClick, position,
                label = stringResource(R.string.home_exit),
                hint = if (row.lookingUp) stringResource(R.string.home_exit_looking_up) else null,
            )
            is HomeRow.Exit -> LinkRow(
                countryText(row.exit.countryCode), onClick, position,
                label = stringResource(R.string.home_exit), hint = leftToRight(row.exit.ip),
            )
            is HomeRow.Bridge ->
                LinkRow(row.value.read(), onClick, position, label = stringResource(R.string.home_bridge))
            is HomeRow.BrowserCheck -> LinkRow(
                stringResource(R.string.home_check), onClick, position,
                hint = stringResource(if (row.allApps) R.string.home_check_hint else R.string.home_check_hint_some),
            )
            is HomeRow.Step ->
                LinkRow(stringResource(row.step.title), onClick, position, hint = stringResource(row.step.hint))
        }
    }
}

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

/** An address stays readable inside a text that runs from right to left. */
internal fun leftToRight(address: String): String =
    BidiFormatter.getInstance().unicodeWrap(address, TextDirectionHeuristicsCompat.LTR)
