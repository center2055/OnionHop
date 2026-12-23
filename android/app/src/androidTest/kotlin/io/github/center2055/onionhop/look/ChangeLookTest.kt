package io.github.center2055.onionhop.look

import android.app.Notification
import android.content.ComponentName
import android.content.Intent
import android.content.pm.PackageManager
import android.content.res.Configuration
import androidx.core.graphics.drawable.IconCompat
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import io.github.center2055.onionhop.AppScope
import io.github.center2055.onionhop.ConnectionState
import io.github.center2055.onionhop.ExitInfo
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.tile.ConnectionTile
import io.github.center2055.onionhop.vpn.StatusNotification
import java.util.Locale
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
import org.junit.Test
import org.junit.runner.RunWith

@RunWith(AndroidJUnit4::class)
class ChangeLookTest {
    private val context = InstrumentationRegistry.getInstrumentation().targetContext
    private val packages = context.packageManager

    @After
    fun showOwnIcon() = context.changeAppLook(AppLook.ONIONHOP)

    /** Through every look and back, so that each one is also taken away again. */
    @Test
    fun theLauncherAlwaysHasExactlyTheChosenIcon() {
        for (look in AppLook.entries + AppLook.ONIONHOP) {
            context.changeAppLook(look)
            assertEquals(look, context.appLook())
            context.takeOwnIconAway()
            assertEquals(listOf(look.alias to context.getString(look.title)), iconsInLauncher())
            assertEquals(look.alias, packages.resolveActivity(context.openAppIntent(), 0)?.activityInfo?.name)
            assertEquals(!look.isHidden, hasTile())
        }
    }

    /** Somebody who is told another name does not find the app any more. */
    @Test
    fun theNameToLookForIsTheOneInTheLauncherWhateverLanguageTheAppHas() {
        val persian = Configuration(context.resources.configuration).apply { setLocale(Locale.forLanguageTag("fa")) }
        val persianApp = context.createConfigurationContext(persian)
        assertNotEquals(context.getString(R.string.look_notes), persianApp.getString(R.string.look_notes))
        for (look in AppLook.entries) {
            context.changeAppLook(look)
            context.takeOwnIconAway()
            assertEquals(listOf(look.alias to persianApp.nameInLauncher(look)), iconsInLauncher())
        }
    }

    @Test
    fun theNotificationOfAHiddenAppIsNeutral() {
        val connected = ConnectionState.Connected(0, Transport.SNOWFLAKE, ExitInfo("192.0.2.7", "se"), AppScope.All)
        context.changeAppLook(AppLook.NOTES)
        val hidden = StatusNotification(context).build(connected)
        assertEquals(context.getString(R.string.look_notes), hidden.extras.getCharSequence(Notification.EXTRA_TITLE))
        assertEquals(context.getString(R.string.hidden_running), hidden.extras.getCharSequence(Notification.EXTRA_TEXT))
        assertEquals(listOf(context.getString(R.string.hidden_action_stop)), hidden.actions.map { it.title })
        assertEquals(R.drawable.ic_look_notes, IconCompat.createFromIcon(context, hidden.smallIcon)?.resId)
        assertEquals(Notification.VISIBILITY_SECRET, hidden.visibility)

        context.changeAppLook(AppLook.ONIONHOP)
        assertFalse(StatusNotification(context).build(connected).visibility == Notification.VISIBILITY_SECRET)
    }

    /** Without the self-test, which only debug builds have. */
    private fun iconsInLauncher(): List<Pair<String, String>> {
        val launcher = Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER).setPackage(context.packageName)
        return packages.queryIntentActivities(launcher, 0).map { it.activityInfo }
            .filterNot { "selftest" in it.name }
            .map { it.name to it.loadLabel(packages).toString() }
    }

    private fun hasTile(): Boolean = try {
        packages.getServiceInfo(ComponentName(context, ConnectionTile::class.java), 0)
        true
    } catch (_: PackageManager.NameNotFoundException) {
        false
    }
}
