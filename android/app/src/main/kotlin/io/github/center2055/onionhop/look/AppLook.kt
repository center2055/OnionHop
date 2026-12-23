package io.github.center2055.onionhop.look

import android.annotation.SuppressLint
import android.app.LocaleManager
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager.COMPONENT_ENABLED_STATE_DEFAULT
import android.content.pm.PackageManager.COMPONENT_ENABLED_STATE_DISABLED
import android.content.pm.PackageManager.COMPONENT_ENABLED_STATE_ENABLED
import android.content.pm.PackageManager.DONT_KILL_APP
import android.content.res.Configuration
import android.content.res.Resources
import android.os.Build
import android.os.LocaleList
import androidx.annotation.DrawableRes
import androidx.annotation.StringRes
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.tile.ConnectionTile

/**
 * The icon and the name of the app: its own, or one that hides it. Each has an `activity-alias` in the manifest. One is
 * turned on, and right after a change also our own, see [takeOwnIconAway].
 */
enum class AppLook(
    alias: String,
    @StringRes val title: Int,
    @DrawableRes val icon: Int,
    /** For the notification, in one colour. */
    @DrawableRes val smallIcon: Int,
) {
    ONIONHOP("MainActivity", R.string.app_name, R.mipmap.ic_launcher, R.drawable.ic_stat_onion),
    NOTES("look.Notes", R.string.look_notes, R.mipmap.ic_look_notes, R.drawable.ic_look_notes),
    CALCULATOR("look.Calculator", R.string.look_calculator, R.mipmap.ic_look_calculator, R.drawable.ic_look_calculator),
    WEATHER("look.Weather", R.string.look_weather, R.mipmap.ic_look_weather, R.drawable.ic_look_weather);

    val alias = "io.github.center2055.onionhop.$alias"
    val isHidden get() = this != ONIONHOP
}

/** Android itself remembers the choice, also when the app is updated. So this is right from the first moment. */
fun Context.appLook(): AppLook =
    AppLook.entries.find { it.isHidden && stateOf(it.alias) == COMPONENT_ENABLED_STATE_ENABLED } ?: AppLook.ONIONHOP

/** The same as a tap on the icon, so that Android shows the start screen and the name that belong to it. */
fun Context.openAppIntent(): Intent = Intent(Intent.ACTION_MAIN)
    .addCategory(Intent.CATEGORY_LAUNCHER)
    .setComponent(ComponentName(this, appLook().alias))
    .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)

/** The name under the icon. Launchers write it in the language of the phone, also if the app is set to another one. */
@SuppressLint("AppBundleLocaleChanges") // we publish APKs, which have all languages
internal fun Context.nameInLauncher(look: AppLook): String {
    val likeThePhone = Configuration(resources.configuration).apply { setLocales(phoneLocales()) }
    return createConfigurationContext(likeThePhone).getString(look.title)
}

private fun Context.phoneLocales(): LocaleList =
    if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
        getSystemService(LocaleManager::class.java).systemLocales
    } else {
        Resources.getSystem().configuration.locales
    }

/**
 * Shows the new icon first, so that there is never none. A hidden app still has its own icon as well until
 * [takeOwnIconAway].
 */
internal fun Context.changeAppLook(look: AppLook) {
    setOn(look.alias, true, isOnAtFirst = !look.isHidden)
    for (other in AppLook.entries - look) if (other.isHidden) setOn(other.alias, false, isOnAtFirst = false)
    // The tile has our name and would give the app away.
    setOn(ConnectionTile::class.java.name, !look.isHidden, isOnAtFirst = true)
}

/**
 * Takes our own icon away if the app is hidden. From Android 10 on, the system then closes the app if it was opened with
 * that icon. So this has to wait until the user has left it.
 */
internal fun Context.takeOwnIconAway() {
    if (appLook().isHidden) setOn(AppLook.ONIONHOP.alias, false, isOnAtFirst = true)
}

private fun Context.stateOf(className: String): Int =
    packageManager.getComponentEnabledSetting(ComponentName(this, className))

private fun Context.setOn(className: String, isOn: Boolean, isOnAtFirst: Boolean) = packageManager.setComponentEnabledSetting(
    ComponentName(this, className),
    when (isOn) {
        isOnAtFirst -> COMPONENT_ENABLED_STATE_DEFAULT
        true -> COMPONENT_ENABLED_STATE_ENABLED
        false -> COMPONENT_ENABLED_STATE_DISABLED
    },
    DONT_KILL_APP,
)
