package io.github.center2055.onionhop.ui.settings

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.input.KeyboardType
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.settings.proxyPortsValid
import io.github.center2055.onionhop.ui.components.QuietButton
import io.github.center2055.onionhop.ui.components.SheetFrame
import io.github.center2055.onionhop.ui.theme.Spacing

/**
 * Edits the two local proxy ports. Invalid or equal values keep the Save button disabled; the connection that is
 * already running is not touched and starts using the new ports after the next reconnect.
 */
@Composable
internal fun ProxyPortsSheet(
    socksPort: Int,
    httpPort: Int,
    onSave: (socksPort: Int, httpPort: Int) -> Unit,
    onDismiss: () -> Unit,
) = SheetFrame(stringResource(R.string.proxy_ports_title), onDismiss) {
    var socksText by rememberSaveable(socksPort) { mutableStateOf(socksPort.toString()) }
    var httpText by rememberSaveable(httpPort) { mutableStateOf(httpPort.toString()) }
    val socks = socksText.toIntOrNull()
    val http = httpText.toIntOrNull()
    val isValid = socks != null && http != null && proxyPortsValid(socks, http)
    val problem = when {
        socks == null || http == null || !proxyPortsValid(socks, http) ->
            if (socks != null && http != null && socks == http) R.string.proxy_ports_same else R.string.proxy_ports_invalid
        else -> null
    }
    Column(verticalArrangement = Arrangement.spacedBy(Spacing.m)) {
        Text(stringResource(R.string.proxy_ports_hint), style = MaterialTheme.typography.bodyMedium)
        PortField(
            text = socksText,
            label = stringResource(R.string.proxy_ports_socks),
            onTextChange = { socksText = it.filter(Char::isDigit).take(5) },
        )
        PortField(
            text = httpText,
            label = stringResource(R.string.proxy_ports_http),
            onTextChange = { httpText = it.filter(Char::isDigit).take(5) },
        )
        if (problem != null && socksText.isNotEmpty() && httpText.isNotEmpty()) {
            Text(stringResource(problem), color = MaterialTheme.colorScheme.error, style = MaterialTheme.typography.bodyMedium)
        }
        QuietButton(
            stringResource(R.string.proxy_ports_save),
            onClick = { if (socks != null && http != null) onSave(socks, http) },
            enabled = isValid,
        )
    }
}

@Composable
private fun PortField(text: String, label: String, onTextChange: (String) -> Unit) = OutlinedTextField(
    value = text,
    onValueChange = onTextChange,
    modifier = Modifier.fillMaxWidth(),
    label = { Text(label) },
    singleLine = true,
    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
    shape = MaterialTheme.shapes.large,
)
