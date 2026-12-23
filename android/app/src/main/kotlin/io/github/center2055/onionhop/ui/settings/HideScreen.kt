package io.github.center2055.onionhop.ui.settings

import android.app.KeyguardManager
import android.content.Context
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectableGroup
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.tooling.preview.Preview
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.LifecycleResumeEffect
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import io.github.center2055.onionhop.OnionHopApp
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.look.AppLook
import io.github.center2055.onionhop.look.lockQuestionNamesApp
import io.github.center2055.onionhop.look.nameInLauncher
import io.github.center2055.onionhop.settings.ChangeSettings
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.ui.LookIcon
import io.github.center2055.onionhop.ui.components.ChoiceRow
import io.github.center2055.onionhop.ui.components.Intro
import io.github.center2055.onionhop.ui.components.RowGap
import io.github.center2055.onionhop.ui.components.RowPosition
import io.github.center2055.onionhop.ui.components.ScreenFrame
import io.github.center2055.onionhop.ui.components.SectionHeader
import io.github.center2055.onionhop.ui.components.SwitchRow
import io.github.center2055.onionhop.ui.theme.OnionHopTheme

/** Another icon and name for people whose phone is looked at by others, and a lock. It also says what stays visible. */
@Composable
fun HideScreen(settings: Settings, onChange: ChangeSettings, onBack: () -> Unit) {
    val context = LocalContext.current
    val app = context.applicationContext as OnionHopApp
    val look by app.look.collectAsStateWithLifecycle()
    var hasScreenLock by remember { mutableStateOf(context.hasScreenLock()) }
    LifecycleResumeEffect(context) {
        hasScreenLock = context.hasScreenLock()
        onPauseOrDispose {}
    }
    val names = remember(context, LocalConfiguration.current) { AppLook.entries.associateWith(context::nameInLauncher) }
    HideChoices(
        look = look,
        onLook = app::changeLook,
        asksForScreenLock = settings.askForScreenLock,
        onAskForScreenLock = { on -> onChange { it.copy(askForScreenLock = on) } },
        hasScreenLock = hasScreenLock,
        onBack = onBack,
        lockNamesApp = lockQuestionNamesApp(),
        nameOf = { names.getValue(it) },
    )
}

/** Without a PIN, a pattern or a password there is nothing that Android could ask for. */
internal fun Context.hasScreenLock(): Boolean = getSystemService(KeyguardManager::class.java).isDeviceSecure

@Composable
internal fun HideChoices(
    look: AppLook,
    onLook: (AppLook) -> Unit,
    asksForScreenLock: Boolean,
    onAskForScreenLock: (Boolean) -> Unit,
    hasScreenLock: Boolean,
    onBack: () -> Unit,
    lockNamesApp: Boolean = true,
    nameOf: @Composable (AppLook) -> String = { stringResource(it.title) },
) = ScreenFrame(stringResource(R.string.hide_title), onBack = onBack) { padding ->
    var hasChanged by rememberSaveable { mutableStateOf(false) }
    Column(Modifier.verticalScroll(rememberScrollState()).padding(padding)) {
        Intro(stringResource(R.string.hide_intro))
        SectionHeader(stringResource(R.string.hide_look))
        Column(Modifier.selectableGroup(), Arrangement.spacedBy(RowGap)) {
            for (each in AppLook.entries) {
                ChoiceRow(
                    title = nameOf(each),
                    selected = each == look,
                    onSelect = {
                        if (each != look) {
                            hasChanged = true
                            onLook(each)
                        }
                    },
                    position = RowPosition(each.ordinal, AppLook.entries.size),
                    trailing = { LookIcon(each, 40.dp) },
                )
            }
        }
        if (hasChanged || look.isHidden) Intro(stringResource(R.string.hide_find, nameOf(look)))
        SectionHeader(stringResource(R.string.hide_lock))
        SwitchRow(
            title = stringResource(R.string.hide_lock_ask),
            checked = asksForScreenLock && hasScreenLock,
            onCheckedChange = onAskForScreenLock,
            position = RowPosition.Single,
            hint = stringResource(if (hasScreenLock) R.string.hide_lock_hint else R.string.hide_lock_missing),
            enabled = hasScreenLock,
        )
        SectionHeader(stringResource(R.string.hide_limits))
        Intro(stringResource(R.string.hide_limit_android))
        Intro(stringResource(R.string.hide_limit_key))
        Intro(stringResource(R.string.hide_limit_panel))
        Intro(stringResource(R.string.hide_limit_open))
        if (lockNamesApp) Intro(stringResource(R.string.hide_limit_lock))
        Intro(stringResource(R.string.hide_limit_tile))
    }
}

@Preview(heightDp = 1200)
@Preview(heightDp = 2200, fontScale = 2f, locale = "fa")
@Composable
private fun HidePreview() = OnionHopTheme { HideChoices(AppLook.NOTES, {}, true, {}, true, {}) }
