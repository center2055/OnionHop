package io.github.center2055.onionhop.ui

import androidx.annotation.DrawableRes
import androidx.annotation.StringRes
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.material3.adaptive.navigationsuite.NavigationSuiteItem
import androidx.compose.material3.adaptive.navigationsuite.NavigationSuiteScaffold
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.dp
import androidx.lifecycle.viewmodel.navigation3.rememberViewModelStoreNavEntryDecorator
import androidx.navigation3.runtime.NavEntry
import androidx.navigation3.runtime.rememberDecoratedNavEntries
import androidx.navigation3.runtime.rememberSaveableStateHolderNavEntryDecorator
import androidx.navigation3.ui.NavDisplay
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.ui.theme.ScreenMotion

/** The navigation bar or, in wide windows, the rail, and next to it the current screen. */
@Composable
fun AppShell(
    showApps: Boolean = true,
    navigator: Navigator = rememberSaveable(saver = Navigator.Saver) { Navigator() },
    screen: @Composable (Destination, Navigator) -> Unit,
) {
    LaunchedEffect(showApps, navigator.top) {
        if (!showApps && navigator.top == Destination.APPS) navigator.open(Destination.HOME)
    }
    NavigationSuiteScaffold(
        navigationItems = {
            for (tab in Tab.entries) {
                if (tab == Tab.APPS && !showApps) continue
                NavigationSuiteItem(
                    selected = navigator.top == tab.destination,
                    onClick = { navigator.open(tab.destination) },
                    icon = { Icon(painterResource(tab.icon), contentDescription = null) },
                    label = { Text(stringResource(tab.label)) },
                )
            }
        },
    ) { Screens(navigator, showApps, screen) }
}

private enum class Tab(val destination: Destination, @StringRes val label: Int, @DrawableRes val icon: Int) {
    HOME(Destination.HOME, R.string.nav_home, R.drawable.ic_home),
    APPS(Destination.APPS, R.string.nav_apps, R.drawable.ic_apps),
    SETTINGS(Destination.SETTINGS, R.string.nav_settings, R.drawable.ic_settings),
}

@Composable
private fun Screens(
    navigator: Navigator,
    showApps: Boolean,
    screen: @Composable (Destination, Navigator) -> Unit,
) {
    val readingDirection = if (LocalLayoutDirection.current == LayoutDirection.Rtl) -1 else 1
    val distance = with(LocalDensity.current) { ScreenMotion.DISTANCE_DP.dp.roundToPx() } * readingDirection

    val entries = Destination.Top.associateWith { key(it) { entriesOf(it, navigator, screen) } }
    // The stored state may still name Apps for the one frame before the effect above goes Home.
    val top = if (!showApps && navigator.top == Destination.APPS) Destination.HOME else navigator.top
    val visible = entries.getValue(Destination.HOME) +
        if (top == Destination.HOME) emptyList() else entries.getValue(top)
    NavDisplay(
        entries = visible,
        onBack = navigator::back,
        transitionSpec = { ScreenMotion.slide(distance) },
        popTransitionSpec = { ScreenMotion.slide(-distance) },
    )
}

/** Also called for the stacks that are not visible, because they keep their state and their view models. */
@Composable
private fun entriesOf(
    top: Destination,
    navigator: Navigator,
    screen: @Composable (Destination, Navigator) -> Unit,
): List<NavEntry<Destination>> {
    // Entries outlive this call, and the screen has to follow the newest state of the connection.
    val currentScreen by rememberUpdatedState(screen)
    return rememberDecoratedNavEntries(
        backStack = navigator.stackOf(top),
        entryDecorators = listOf(rememberSaveableStateHolderNavEntryDecorator(), rememberViewModelStoreNavEntryDecorator()),
        entryProvider = { destination ->
            NavEntry(
                key = destination,
                // The bridge screen can be open over Home and over Settings at the same time.
                contentKey = "$top $destination",
                metadata = if (destination in Destination.Top) switchMotion else emptyMap(),
            ) { currentScreen(it, navigator) }
        },
    )
}

private val switchMotion =
    NavDisplay.transitionSpec { ScreenMotion.switch } + NavDisplay.popTransitionSpec { ScreenMotion.switch }
