package io.github.center2055.onionhop.ui.logs

import android.content.ClipData
import android.content.Context
import android.content.Intent
import android.os.Build
import androidx.annotation.DrawableRes
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshotFlow
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.ClipEntry
import androidx.compose.ui.platform.LocalClipboard
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.style.TextDirection
import androidx.compose.ui.tooling.preview.Preview
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.log.LogBook
import io.github.center2055.onionhop.log.LogLine
import io.github.center2055.onionhop.ui.components.EmptyState
import io.github.center2055.onionhop.ui.components.Intro
import io.github.center2055.onionhop.ui.components.ScreenFrame
import io.github.center2055.onionhop.ui.theme.OnionHopTheme
import io.github.center2055.onionhop.ui.theme.Spacing
import io.github.center2055.onionhop.ui.tryToOpen
import java.time.Instant
import java.time.ZoneId
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.drop
import kotlinx.coroutines.flow.transform
import kotlinx.coroutines.launch

@Composable
fun LogsScreen(logBook: LogBook, onBack: () -> Unit) {
    val context = LocalContext.current
    val clipboard = LocalClipboard.current
    val snackbar = remember { SnackbarHostState() }
    val scope = rememberCoroutineScope()
    val copied = stringResource(R.string.logs_copied)
    val linesAtFirst = remember(logBook) { logBook.lines.value }
    val updates = remember(logBook) {
        // Tor can write many lines at once, and drawing each of them would make old phones slow.
        logBook.lines.transform {
            emit(it)
            delay(UPDATE_INTERVAL_MILLIS)
        }
    }
    val lines by updates.collectAsStateWithLifecycle(linesAtFirst)

    fun text() = logText(logBook.lines.value, ZoneId.systemDefault(), logHeader())

    ScreenFrame(
        title = stringResource(R.string.logs_title),
        onBack = onBack,
        actions = {
            if (lines.isNotEmpty()) {
                LogAction(R.drawable.ic_copy, stringResource(R.string.logs_copy)) {
                    scope.launch {
                        clipboard.setClipEntry(ClipEntry(ClipData.newPlainText(null, text())))
                        // Newer versions of Android show by themselves what was copied.
                        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.TIRAMISU) snackbar.showSnackbar(copied)
                    }
                }
                LogAction(R.drawable.ic_share, stringResource(R.string.logs_share)) { context.share(text()) }
                LogAction(R.drawable.ic_delete, stringResource(R.string.logs_clear), logBook::clear)
            }
        },
        snackbar = snackbar,
    ) { padding -> LogContent(lines, padding) }
}

private const val UPDATE_INTERVAL_MILLIS = 250L

private fun Context.share(text: String) {
    val send = Intent(Intent.ACTION_SEND).setType("text/plain").putExtra(Intent.EXTRA_TEXT, text)
    tryToOpen(Intent.createChooser(send, null))
}

@Composable
private fun LogAction(@DrawableRes icon: Int, label: String, onClick: () -> Unit) =
    IconButton(onClick) { Icon(painterResource(icon), label) }

@Composable
private fun LogContent(lines: List<LogLine>, padding: PaddingValues) = Column(Modifier.padding(padding)) {
    if (lines.isEmpty()) {
        EmptyState(stringResource(R.string.logs_empty))
    } else {
        Intro(stringResource(R.string.logs_hidden))
        LogLines(lines)
    }
}

/** Newest at the bottom, and it stays there unless the user has scrolled up to read. */
@Composable
private fun LogLines(lines: List<LogLine>) {
    val list = rememberLazyListState()
    val zone = remember { ZoneId.systemDefault() }
    var followsNewest by rememberSaveable { mutableStateOf(true) }
    LaunchedEffect(list) {
        snapshotFlow { list.isScrollInProgress }.drop(1).collect { if (!it) followsNewest = !list.canScrollForward }
    }
    LaunchedEffect(lines) {
        if (followsNewest) list.scrollToItem(lines.lastIndex)
    }
    LazyColumn(Modifier.fillMaxSize(), list, PaddingValues(horizontal = Spacing.l, vertical = Spacing.s)) {
        items(lines) { line ->
            Text(
                line.shown(zone),
                style = MaterialTheme.typography.labelMedium.copy(
                    fontFamily = FontFamily.Monospace,
                    textDirection = TextDirection.Ltr,
                ),
            )
        }
    }
}

@Preview
@Preview(locale = "fa", fontScale = 2f)
@Composable
private fun LogContentPreview() = OnionHopTheme {
    ScreenFrame("Log", onBack = {}) { padding ->
        LogContent(List(5) { LogLine(Instant.EPOCH, "Bootstrapped ${it * 10}%: connecting to [ip]") }, padding)
    }
}
