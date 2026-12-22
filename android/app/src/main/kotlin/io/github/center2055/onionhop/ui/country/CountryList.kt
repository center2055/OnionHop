package io.github.center2055.onionhop.ui.country

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.selection.selectableGroup
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.tooling.preview.Preview
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.countryName
import io.github.center2055.onionhop.ui.components.ChoiceRow
import io.github.center2055.onionhop.ui.components.EmptyState
import io.github.center2055.onionhop.ui.components.Intro
import io.github.center2055.onionhop.ui.components.RowGap
import io.github.center2055.onionhop.ui.components.RowPosition
import io.github.center2055.onionhop.ui.components.ScreenFrame
import io.github.center2055.onionhop.ui.components.SearchField
import io.github.center2055.onionhop.ui.theme.OnionHopTheme
import io.github.center2055.onionhop.ui.theme.Spacing
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/** The choice of no special country, which is what most people want. */
internal data class NoCountry(val title: String, val hint: String)

/** Names and sorts the countries in the background. Null until that is done, or while there are no [codes] yet. */
@Composable
internal fun rememberCountries(codes: Set<String>?): List<Country>? {
    val language = LocalConfiguration.current.locales[0]
    return produceState<List<Country>?>(null, codes, language) {
        if (codes != null) value = withContext(Dispatchers.Default) { countries(codes, language) }
    }.value
}

/** One of the [countries], or none: then [selected] is null. */
@Composable
internal fun CountryList(
    intro: String,
    noCountry: NoCountry,
    countries: List<Country>?,
    selected: String?,
    onSelect: (String?) -> Unit,
    padding: PaddingValues,
    hint: @Composable (Country) -> String? = { null },
) {
    var query by rememberSaveable { mutableStateOf("") }
    // Would be far down in the list. It stays at the top until the screen is opened again, so that no row jumps away.
    val chosenBefore = remember { selected }
    val onTop = countries.orEmpty().filter { it.code == chosenBefore }
    val found = remember(countries, query) {
        countries?.let { if (query.isBlank()) it - onTop.toSet() else it.search(query) }
    }

    LazyColumn(
        modifier = Modifier.fillMaxSize().selectableGroup(),
        contentPadding = padding,
        verticalArrangement = Arrangement.spacedBy(RowGap),
    ) {
        item { Intro(intro) }
        item { SearchField(query, { query = it }, stringResource(R.string.country_search), Modifier.padding(bottom = Spacing.s)) }
        if (query.isBlank()) {
            item {
                ChoiceRow(
                    title = noCountry.title,
                    selected = selected == null,
                    onSelect = { onSelect(null) },
                    position = RowPosition(0, onTop.size + 1),
                    hint = noCountry.hint,
                )
            }
            itemsIndexed(onTop, key = { _, country -> country.code }) { index, country ->
                CountryRow(country, selected, onSelect, RowPosition(index + 1, onTop.size + 1), hint(country))
            }
            item { Spacer(Modifier.height(Spacing.l)) }
        }
        if (found?.isEmpty() == true) item { EmptyState(stringResource(R.string.country_no_match, query.trim())) }
        itemsIndexed(found.orEmpty(), key = { _, country -> country.code }) { index, country ->
            CountryRow(country, selected, onSelect, RowPosition(index, found.orEmpty().size), hint(country))
        }
    }
}

@Composable
private fun CountryRow(
    country: Country,
    selected: String?,
    onSelect: (String?) -> Unit,
    position: RowPosition,
    hint: String?,
) = ChoiceRow(country.name, country.code == selected, { onSelect(country.code) }, position, hint = hint)

@Preview
@Preview(locale = "fa")
@Preview(fontScale = 2f)
@Composable
private fun CountryListPreview() = OnionHopTheme {
    ScreenFrame("Exit", onBack = {}) { padding ->
        CountryList(
            intro = "The country that websites see.",
            noCountry = NoCountry("Any country", "Tor chooses. Recommended."),
            countries = listOf("at", "de", "nl", "se").map { Country(it, countryName(it, LocalConfiguration.current.locales[0]), "") },
            selected = "de",
            onSelect = {},
            padding = padding,
        )
    }
}
