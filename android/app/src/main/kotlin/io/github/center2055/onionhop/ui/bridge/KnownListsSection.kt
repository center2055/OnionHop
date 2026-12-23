package io.github.center2055.onionhop.ui.bridge

import android.text.format.DateFormat
import androidx.annotation.StringRes
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.connect.RefreshResult
import io.github.center2055.onionhop.connect.RefreshState
import io.github.center2055.onionhop.textLocale
import io.github.center2055.onionhop.ui.components.ActionRow
import io.github.center2055.onionhop.ui.components.Intro
import io.github.center2055.onionhop.ui.components.RowGap
import io.github.center2055.onionhop.ui.components.RowPosition
import io.github.center2055.onionhop.ui.components.SectionHeader

/** Where the bridges for the scan come from, and a way to get newer ones now. */
@Composable
internal fun KnownListsSection(lists: KnownLists, onRenew: () -> Unit) =
    Column(verticalArrangement = Arrangement.spacedBy(RowGap)) {
        SectionHeader(stringResource(R.string.scan_lists))
        Intro(stringResource(R.string.scan_lists_intro))
        ActionRow(
            title = stringResource(R.string.scan_lists_renew),
            onClick = onRenew,
            position = RowPosition.Single,
            modifier = Modifier.semantics { liveRegion = LiveRegionMode.Polite },
            hint = listOfNotNull(ageText(lists.renewedAtMillis), lists.note?.let { stringResource(it) }).joinToString("\n"),
            enabled = lists.state != RefreshState.NOT_CONNECTED,
            isBusy = lists.state == RefreshState.RUNNING,
        )
    }

@Composable
private fun ageText(renewedAtMillis: Long?): String {
    if (renewedAtMillis == null) return stringResource(R.string.scan_lists_bundled)
    val locale = textLocale()
    if (!isToday(renewedAtMillis)) return stringResource(R.string.scan_lists_date, shortDate(renewedAtMillis, locale))
    val is24Hour = DateFormat.is24HourFormat(LocalContext.current)
    return stringResource(R.string.scan_lists_today, shortTime(renewedAtMillis, locale, is24Hour))
}

/** What stands in the way, what happens right now, or what became of the last tap. */
@get:StringRes
internal val KnownLists.note: Int?
    get() = when (state) {
        RefreshState.NOT_CONNECTED -> R.string.scan_lists_connect
        RefreshState.RUNNING -> R.string.scan_lists_running
        RefreshState.READY -> when (result) {
            null -> null
            RefreshResult.DONE -> R.string.scan_lists_done
            RefreshResult.UP_TO_DATE -> R.string.scan_lists_fresh
            RefreshResult.FAILED -> R.string.scan_lists_failed
        }
    }
