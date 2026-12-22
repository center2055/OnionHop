package io.github.center2055.onionhop.ui.about

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.platform.LocalResources
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextDirection
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.ui.components.Intro
import io.github.center2055.onionhop.ui.components.LinkRow
import io.github.center2055.onionhop.ui.components.RowGap
import io.github.center2055.onionhop.ui.components.RowPosition
import io.github.center2055.onionhop.ui.components.ScreenFrame
import io.github.center2055.onionhop.ui.theme.Spacing

@Composable
fun LicencesScreen(onBack: () -> Unit) {
    var open by rememberSaveable { mutableStateOf<Licence?>(null) }
    val list = rememberLazyListState()
    open?.let { licence ->
        BackHandler { open = null }
        LicenceText(licence, onBack = { open = null })
        return
    }
    ScreenFrame(stringResource(R.string.licences_title), onBack = onBack) { padding ->
        LazyColumn(state = list, contentPadding = padding, verticalArrangement = Arrangement.spacedBy(RowGap)) {
            item { Intro(stringResource(R.string.licences_intro)) }
            itemsIndexed(Licence.entries) { index, licence ->
                LinkRow(
                    title = licence.project,
                    onClick = { open = licence },
                    position = RowPosition(index, Licence.entries.size),
                    label = licence.part?.let { stringResource(it) },
                    hint = licence.licence,
                )
            }
        }
    }
}

@Composable
private fun LicenceText(licence: Licence, onBack: () -> Unit) = ScreenFrame(licence.project, onBack = onBack) { padding ->
    val assets = LocalResources.current.assets
    val paragraphs by produceState(emptyList<String>(), licence) { value = licence.load(assets) }
    LazyColumn(contentPadding = padding, verticalArrangement = Arrangement.spacedBy(Spacing.m)) {
        items(paragraphs) {
            Text(it, style = MaterialTheme.typography.labelMedium.copy(textDirection = TextDirection.Ltr))
        }
    }
}
