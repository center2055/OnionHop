package io.github.center2055.onionhop.ui.apps

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.ui.theme.Spacing

/**
 * What the selected mode means for the user's real address. With [blocksOthers] Android itself keeps every app
 * outside the VPN off the internet.
 */
@Composable
internal fun ModeNotice(mode: AppMode, nothingChosen: Boolean, blocksOthers: Boolean) =
    Column(verticalArrangement = Arrangement.spacedBy(Spacing.m)) {
        when (mode) {
            AppMode.ALL -> PlainText(stringResource(R.string.apps_all_text))
            AppMode.ONLY -> Warning(
                stringResource(
                    when {
                        nothingChosen -> R.string.apps_only_none
                        blocksOthers -> R.string.apps_only_text_blocked
                        else -> R.string.apps_only_text
                    },
                ),
            )
            AppMode.EXCEPT -> Warning(
                stringResource(if (blocksOthers) R.string.apps_except_text_blocked else R.string.apps_except_text),
            )
        }
        if (mode != AppMode.ONLY && !blocksOthers) PlainText(stringResource(R.string.apps_calls))
        PlainText(stringResource(R.string.apps_other_profiles))
    }

@Composable
private fun PlainText(text: String) = Text(
    text,
    Modifier.padding(horizontal = Spacing.s),
    color = MaterialTheme.colorScheme.onSurfaceVariant,
    style = MaterialTheme.typography.bodyMedium,
)

@Composable
private fun Warning(text: String) = Surface(
    shape = MaterialTheme.shapes.large,
    color = MaterialTheme.colorScheme.secondaryContainer,
) {
    Row(Modifier.padding(Spacing.l), horizontalArrangement = Arrangement.spacedBy(Spacing.m)) {
        Icon(painterResource(R.drawable.ic_warning), contentDescription = null)
        Text(text, Modifier.weight(1f), style = MaterialTheme.typography.bodyMedium)
    }
}
