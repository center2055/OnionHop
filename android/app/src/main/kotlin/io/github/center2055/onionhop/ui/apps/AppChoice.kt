package io.github.center2055.onionhop.ui.apps

import androidx.annotation.StringRes
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.vpn.AppRule

/** An [AppRule] without its apps. */
enum class AppMode(@StringRes val label: Int) {
    ALL(R.string.apps_mode_all),
    ONLY(R.string.apps_mode_only),
    EXCEPT(R.string.apps_mode_except),
}

internal val AppRule.mode: AppMode
    get() = when (this) {
        AppRule.All -> AppMode.ALL
        is AppRule.Only -> AppMode.ONLY
        is AppRule.Except -> AppMode.EXCEPT
    }

internal val AppRule.chosen: Set<String>
    get() = when (this) {
        AppRule.All -> emptySet()
        is AppRule.Only -> packages
        is AppRule.Except -> packages
    }

internal fun AppRule.withApp(packageName: String, isChosen: Boolean): AppRule {
    val packages = if (isChosen) chosen + packageName else chosen - packageName
    return when (this) {
        AppRule.All -> this
        is AppRule.Only -> AppRule.Only(packages)
        is AppRule.Except -> AppRule.Except(packages)
    }
}

/**
 * Every mode keeps its own apps. Taking them over from one mode to the other would send exactly the wrong apps
 * around Tor.
 */
internal fun Settings.withAppMode(mode: AppMode): Settings {
    if (mode == apps.mode) return this
    val kept = when (val rule = apps) {
        AppRule.All -> this
        is AppRule.Only -> copy(lastOnlyApps = rule.packages)
        is AppRule.Except -> copy(lastExceptApps = rule.packages)
    }
    return kept.copy(
        apps = when (mode) {
            AppMode.ALL -> AppRule.All
            AppMode.ONLY -> AppRule.Only(kept.lastOnlyApps)
            AppMode.EXCEPT -> AppRule.Except(kept.lastExceptApps)
        },
    )
}
