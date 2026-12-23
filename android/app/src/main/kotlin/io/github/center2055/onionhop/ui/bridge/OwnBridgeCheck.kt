package io.github.center2055.onionhop.ui.bridge

import androidx.annotation.StringRes
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.pluralStringResource
import androidx.compose.ui.res.stringResource
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.connect.ScanPhase
import io.github.center2055.onionhop.connect.ScanState
import io.github.center2055.onionhop.core.bridge.LastCheck
import io.github.center2055.onionhop.textLocale
import io.github.center2055.onionhop.ui.components.QuietButton
import io.github.center2055.onionhop.ui.theme.Spacing

/**
 * Checks all of the user's bridges. [silentCount] of them can be deleted, because they did not answer and others of
 * their kind did.
 */
@Composable
internal fun OwnBridgeCheck(
    scan: ScanState,
    silentCount: Int,
    onCheck: (ignoresSignIn: Boolean) -> Unit,
    onStop: () -> Unit,
    onDeleteSilent: () -> Unit,
) = Column(
    Modifier.padding(start = Spacing.l, end = Spacing.l, bottom = Spacing.l),
    verticalArrangement = Arrangement.spacedBy(Spacing.m),
) {
    Text(
        stringResource(R.string.own_bridges_check_hint),
        color = MaterialTheme.colorScheme.onSurfaceVariant,
        style = MaterialTheme.typography.bodyMedium,
    )
    FlowRow(
        horizontalArrangement = Arrangement.spacedBy(Spacing.s),
        verticalArrangement = Arrangement.spacedBy(Spacing.s),
    ) {
        val isStuck = scan.phase == ScanPhase.SIGN_IN
        if (scan.isRunning) {
            QuietButton(stringResource(R.string.scan_stop), onStop)
        } else {
            val check = if (isStuck && !scan.foundNothing) R.string.scan_anyway else R.string.own_bridges_check
            QuietButton(stringResource(check), { onCheck(isStuck) })
        }
        if (silentCount > 0) {
            QuietButton(pluralStringResource(R.plurals.own_bridges_delete_silent, silentCount, silentCount), onDeleteSilent)
        }
    }
    ScanStatus(scan, R.string.own_bridges_none_answered)
}

/** Such as "Answers in 45 ms (today)". */
@Composable
internal fun lastCheckText(check: LastCheck): String {
    val day = if (isToday(check.atMillis)) stringResource(R.string.own_bridges_today) else shortDate(check.atMillis, textLocale())
    val millis = check.millis
    return if (check.answered && millis != null) stringResource(R.string.own_bridges_answers_in, millis, day)
    else stringResource(check.textWithoutTime, day)
}

@get:StringRes
private val LastCheck.textWithoutTime: Int
    get() = if (answered) R.string.own_bridges_answers else R.string.own_bridges_silent
