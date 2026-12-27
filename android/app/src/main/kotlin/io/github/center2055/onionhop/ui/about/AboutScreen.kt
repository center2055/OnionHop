package io.github.center2055.onionhop.ui.about

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.SnackbarHostState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.tooling.preview.Preview
import io.github.center2055.onionhop.BuildConfig
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.connect.UpdateStatus
import io.github.center2055.onionhop.core.update.LatestVersion
import io.github.center2055.onionhop.ui.Destination
import io.github.center2055.onionhop.ui.components.ActionRow
import io.github.center2055.onionhop.ui.components.Intro
import io.github.center2055.onionhop.ui.components.LinkRow
import io.github.center2055.onionhop.ui.components.RowGap
import io.github.center2055.onionhop.ui.components.RowPosition
import io.github.center2055.onionhop.ui.components.ScreenFrame
import io.github.center2055.onionhop.ui.home.DOWNLOADS
import io.github.center2055.onionhop.ui.home.newVersionText
import io.github.center2055.onionhop.ui.theme.OnionHopTheme
import io.github.center2055.onionhop.ui.tryToBrowse
import kotlinx.coroutines.launch

private const val WEBSITE = "https://www.onionhop.de"
private const val SOURCE_CODE = "https://github.com/center2055/OnionHop"
private const val ISSUES = "$SOURCE_CODE/issues"
private const val TELEGRAM = "https://t.me/centerhop"
private const val DISCORD = "https://discord.gg/y3MVspPzKQ"
private const val DONATIONS = "https://ko-fi.com/center2055"

/** [torVersion] is null until Tor has said it, or if it cannot. Without an [updateStatus] a store looks after updates. */
@Composable
fun AboutScreen(
    torVersion: String?,
    onOpen: (Destination) -> Unit,
    onBack: () -> Unit,
    newVersion: LatestVersion? = null,
    updateStatus: UpdateStatus? = null,
    onCheckForUpdates: () -> Unit = {},
) {
    val context = LocalContext.current
    val snackbar = remember { SnackbarHostState() }
    val scope = rememberCoroutineScope()
    val noBrowser = stringResource(R.string.about_no_browser)
    About(
        torVersion = torVersion,
        onBrowse = { if (!context.tryToBrowse(it)) scope.launch { snackbar.showSnackbar(noBrowser) } },
        onLicences = { onOpen(Destination.LICENCES) },
        onBack = onBack,
        snackbar = snackbar,
        newVersion,
        updateStatus,
        onCheckForUpdates,
    )
}

@Composable
private fun About(
    torVersion: String?,
    onBrowse: (String) -> Unit,
    onLicences: () -> Unit,
    onBack: () -> Unit,
    snackbar: SnackbarHostState,
    newVersion: LatestVersion?,
    updateStatus: UpdateStatus?,
    onCheckForUpdates: () -> Unit,
) = ScreenFrame(stringResource(R.string.about_title), onBack = onBack, snackbar = snackbar) { padding ->
    val above = if (newVersion == null && updateStatus == null) 0 else 1
    fun position(index: Int) = RowPosition(above + index, above + 7)

    Column(
        Modifier.verticalScroll(rememberScrollState()).padding(padding),
        verticalArrangement = Arrangement.spacedBy(RowGap),
    ) {
        Intro(stringResource(R.string.about_text))
        Intro(versions(torVersion))
        // The new version takes the place of the button that found it, so nothing moves.
        if (newVersion != null) {
            LinkRow(
                newVersionText(newVersion), { onBrowse(DOWNLOADS) }, RowPosition(0, above + 7),
                hint = stringResource(R.string.home_new_version_hint),
            )
        } else if (updateStatus != null) {
            ActionRow(
                stringResource(R.string.about_check), onCheckForUpdates, RowPosition(0, above + 7),
                hint = stringResource(updateStatus.hint),
                enabled = updateStatus != UpdateStatus.NOT_CONNECTED,
                isBusy = updateStatus == UpdateStatus.ASKING,
            )
        }
        LinkRow(stringResource(R.string.about_website), { onBrowse(WEBSITE) }, position(0), hint = WEBSITE)
        LinkRow(stringResource(R.string.about_telegram), { onBrowse(TELEGRAM) }, position(1), hint = TELEGRAM)
        LinkRow(stringResource(R.string.about_discord), { onBrowse(DISCORD) }, position(2), hint = DISCORD)
        LinkRow(stringResource(R.string.about_source), { onBrowse(SOURCE_CODE) }, position(3), hint = SOURCE_CODE)
        LinkRow(
            title = stringResource(R.string.about_issues),
            onClick = { onBrowse(ISSUES) },
            position = position(4),
            hint = stringResource(R.string.about_issues_hint),
        )
        LinkRow(stringResource(R.string.about_support), { onBrowse(DONATIONS) }, position(5), hint = DONATIONS)
        LinkRow(stringResource(R.string.licences_title), onLicences, position(6))
        Intro(stringResource(R.string.about_links_note))
        Intro(stringResource(R.string.about_tor))
    }
}

private val UpdateStatus.hint
    get() = when (this) {
        UpdateStatus.NOT_CONNECTED -> R.string.about_check_not_connected
        UpdateStatus.READY -> R.string.about_check_hint
        UpdateStatus.ASKING -> R.string.about_check_asking
        UpdateStatus.ANSWERED -> R.string.about_check_newest
        UpdateStatus.NO_ANSWER -> R.string.about_check_no_answer
    }

/** Always two lines, so that nothing moves when Tor's version arrives. */
@Composable
private fun versions(torVersion: String?): String {
    val ours = stringResource(R.string.about_version, BuildConfig.VERSION_NAME)
    val tor = torVersion?.let { stringResource(R.string.about_tor_version, it) }.orEmpty()
    return "$ours\n$tor"
}

@Preview
@Preview(heightDp = 1400, fontScale = 2f, locale = "fa")
@Composable
private fun AboutPreview() = OnionHopTheme {
    About("0.4.9.18", {}, {}, {}, remember { SnackbarHostState() }, LatestVersion(3_14_00_90, "3.14.0"), null, {})
}
