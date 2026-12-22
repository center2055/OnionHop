package io.github.center2055.onionhop.ui.home

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.Text
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.ui.components.ChoiceRow
import io.github.center2055.onionhop.ui.components.EmptyState
import io.github.center2055.onionhop.ui.components.RowGap
import io.github.center2055.onionhop.ui.components.RowPosition
import io.github.center2055.onionhop.ui.components.SearchField
import io.github.center2055.onionhop.ui.theme.Spacing

/** Lets the user say where they are. [selected] and the answer are two lowercase letters, or null to find it out. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun CountrySheet(selected: String?, onSelect: (String?) -> Unit, onDismiss: () -> Unit) {
    val locale = currentLocale()
    val countries = remember(locale) { allCountries(locale) }
    var query by rememberSaveable { mutableStateOf("") }
    val found = remember(countries, query) { countries.filter { it.matches(query) } }
    ModalBottomSheet(
        onDismissRequest = onDismiss,
        sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true),
        containerColor = MaterialTheme.colorScheme.background,
    ) {
        Text(
            stringResource(R.string.home_country),
            Modifier.padding(horizontal = Spacing.textMargin).semantics { heading() },
            style = MaterialTheme.typography.titleLarge,
        )
        SearchField(query, { query = it }, stringResource(R.string.home_country_search), Modifier.padding(Spacing.l))
        LazyColumn(
            contentPadding = PaddingValues(start = Spacing.cardMargin, end = Spacing.cardMargin, bottom = Spacing.xl),
            verticalArrangement = Arrangement.spacedBy(RowGap),
        ) {
            if (query.isBlank()) {
                item {
                    ChoiceRow(
                        stringResource(R.string.home_country_automatic), selected == null, { onSelect(null) },
                        RowPosition.Single, Modifier.padding(bottom = Spacing.s),
                    )
                }
            }
            itemsIndexed(found, key = { _, country -> country.code }) { index, country ->
                ChoiceRow(
                    country.name, country.code == selected, { onSelect(country.code) }, RowPosition(index, found.size),
                )
            }
            if (found.isEmpty()) item { EmptyState(stringResource(R.string.home_country_none, query)) }
        }
    }
}
