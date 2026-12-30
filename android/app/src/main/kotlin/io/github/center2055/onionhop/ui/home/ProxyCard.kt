package io.github.center2055.onionhop.ui.home

import android.content.ClipData
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalClipboard
import androidx.compose.ui.platform.toClipEntry
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.ui.leftToRight
import io.github.center2055.onionhop.ui.theme.Spacing
import io.github.center2055.onionhop.ui.theme.withEvenDigits
import kotlinx.coroutines.launch

/**
 * The two addresses that a proxy client can use, with a copy button each. The host is loopback unless the current
 * connection was allowed to listen on the local network; a missing local address leaves loopback on screen with an
 * explanation instead of advertising an address that does not exist.
 */
@Composable
internal fun ProxyCard(proxy: HomeProxy, onCopied: () -> Unit) = Column(
    Modifier.fillMaxWidth().padding(horizontal = Spacing.s),
    verticalArrangement = Arrangement.spacedBy(Spacing.xs),
    horizontalAlignment = Alignment.CenterHorizontally,
) {
    Text(
        stringResource(R.string.home_proxy_ready, proxy.socksPort, proxy.httpPort),
        color = MaterialTheme.colorScheme.onSurfaceVariant,
        textAlign = TextAlign.Center,
        style = MaterialTheme.typography.bodyMedium,
    )
    ProxyAddressRow(
        label = stringResource(R.string.home_proxy_socks5),
        address = "${proxy.socksHost}:${proxy.socksPort}",
        onCopied = onCopied,
    )
    ProxyAddressRow(
        label = stringResource(R.string.home_proxy_http),
        address = "${proxy.httpHost}:${proxy.httpPort}",
        onCopied = onCopied,
    )
    if (proxy.isLanAddressMissing) {
        Text(
            stringResource(R.string.home_proxy_lan_unavailable),
            color = MaterialTheme.colorScheme.onSurfaceVariant,
            textAlign = TextAlign.Center,
            style = MaterialTheme.typography.bodyMedium,
        )
    }
}

@Composable
private fun ProxyAddressRow(label: String, address: String, onCopied: () -> Unit) {
    val clipboard = LocalClipboard.current
    val coroutines = rememberCoroutineScope()
    val copyLabel = stringResource(R.string.home_address_copy)
    Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
        Text(
            label,
            Modifier.width(64.dp),
            style = MaterialTheme.typography.titleSmall,
        )
        Text(
            leftToRight(address),
            Modifier.weight(1f),
            style = MaterialTheme.typography.bodyMedium.withEvenDigits,
            maxLines = 1,
        )
        IconButton(onClick = {
            coroutines.launch {
                clipboard.setClipEntry(ClipData.newPlainText(label, address).toClipEntry())
                onCopied()
            }
        }) {
            Icon(painterResource(R.drawable.ic_copy), contentDescription = copyLabel)
        }
    }
}
