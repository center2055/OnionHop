package io.github.center2055.onionhop.ui.bridge

import androidx.annotation.StringRes
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.pluralStringResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.connect.ScanPhase
import io.github.center2055.onionhop.connect.ScanState
import io.github.center2055.onionhop.ui.theme.Spacing

/** How far a scan is or how it ended. [nothingAnswered] is what to say then. TalkBack hears only some of the steps. */
@Composable
internal fun ScanStatus(scan: ScanState, @StringRes nothingAnswered: Int, modifier: Modifier = Modifier) {
    if (scan.phase == ScanPhase.READY) return
    val text = scan.text(nothingAnswered, scan.results.size)
    val spoken = scan.text(nothingAnswered, scan.spokenCount)
    Column(modifier.fillMaxWidth(), Arrangement.spacedBy(Spacing.s)) {
        if (scan.isRunning) {
            LinearProgressIndicator(
                progress = { if (scan.total == 0) 0f else scan.results.size.toFloat() / scan.total },
                modifier = Modifier.fillMaxWidth().clearAndSetSemantics {},
            )
        }
        if (scan.isRunning && scan.total == 0) return@Column // It is still reading the lists.
        Text(
            text,
            Modifier.semantics {
                liveRegion = LiveRegionMode.Polite
                contentDescription = spoken
            },
            style = MaterialTheme.typography.bodyMedium,
        )
    }
}

@Composable
private fun ScanState.text(@StringRes nothingAnswered: Int, checked: Int): String {
    val obstacle = obstacle(nothingAnswered)
    return when {
        obstacle != null -> stringResource(obstacle)
        isRunning -> stringResource(R.string.scan_progress, checked, total)
        else -> pluralStringResource(R.plurals.scan_done, answers.size, checked, total, answers.size)
    }
}

/** What to say if the scan did not get what it was for. Null if it runs or has numbers to show. */
@StringRes
internal fun ScanState.obstacle(@StringRes nothingAnswered: Int): Int? = when (phase) {
    ScanPhase.OFFLINE -> R.string.scan_offline
    ScanPhase.SIGN_IN -> R.string.scan_sign_in
    ScanPhase.NETWORK_CHANGED -> R.string.scan_network_changed
    ScanPhase.DONE -> nothingAnswered.takeIf { answers.isEmpty() }
    ScanPhase.READY, ScanPhase.RUNNING, ScanPhase.STOPPED -> null
}

/** Grows in a few big steps while the scan runs, so that TalkBack does not talk all the time. */
internal val ScanState.spokenCount: Int
    get() = if (isRunning) results.size - results.size % maxOf(total / 4, 5) else results.size
