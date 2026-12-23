package io.github.center2055.onionhop.ui.bridge

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.pluralStringResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.input.KeyboardCapitalization
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextDirection
import androidx.compose.ui.text.style.TextOverflow
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.ui.theme.Spacing

/** For bridge lines, which read from left to right in every language. Below it stands what is wrong with [rejected] lines. */
@Composable
internal fun BridgeField(text: String, onTextChange: (String) -> Unit, rejected: List<RejectedLine>, modifier: Modifier = Modifier) =
    Column(modifier, Arrangement.spacedBy(Spacing.s)) {
        PrivateKeyboard {
            OutlinedTextField(
                value = text,
                onValueChange = onTextChange,
                modifier = Modifier.fillMaxWidth(),
                textStyle = MaterialTheme.typography.bodyMedium.copy(
                    fontFamily = FontFamily.Monospace,
                    textDirection = TextDirection.Ltr,
                ),
                label = { Text(stringResource(R.string.own_bridges_field)) },
                isError = rejected.isNotEmpty(),
                keyboardOptions = KeyboardOptions(
                    capitalization = KeyboardCapitalization.None,
                    autoCorrectEnabled = false,
                    keyboardType = KeyboardType.Ascii,
                ),
                minLines = 3,
                maxLines = 8,
                shape = MaterialTheme.shapes.large,
            )
        }
        if (rejected.isNotEmpty()) RejectedLines(rejected)
    }

@Composable
private fun RejectedLines(lines: List<RejectedLine>) = Column(
    Modifier.padding(horizontal = Spacing.l).semantics { liveRegion = LiveRegionMode.Polite },
    verticalArrangement = Arrangement.spacedBy(Spacing.s),
) {
    Text(
        pluralStringResource(R.plurals.own_bridges_rejected, lines.size, lines.size),
        color = MaterialTheme.colorScheme.error,
        style = MaterialTheme.typography.bodyMedium,
    )
    for (line in lines.take(MAX_REASONS)) {
        Column {
            Text(
                line.text,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
                style = MaterialTheme.typography.labelMedium.copy(
                    fontFamily = FontFamily.Monospace,
                    textDirection = TextDirection.Ltr,
                ),
            )
            Text(stringResource(line.problem.reason), style = MaterialTheme.typography.bodyMedium)
        }
    }
}

/** Somebody may paste a whole web page. */
private const val MAX_REASONS = 20
