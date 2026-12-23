package io.github.center2055.onionhop.look

import android.app.Activity
import android.content.ComponentName
import android.content.pm.PackageManager.COMPONENT_ENABLED_STATE_DISABLED
import android.os.Build
import android.os.SystemClock
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import androidx.test.runner.lifecycle.ActivityLifecycleMonitorRegistry
import androidx.test.runner.lifecycle.Stage
import androidx.test.uiautomator.UiDevice
import io.github.center2055.onionhop.AppActivity
import io.github.center2055.onionhop.OnionHopApp
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith

/** Opens the app with its own icon, as people do, and hides it. */
@RunWith(AndroidJUnit4::class)
class ChangeLookOnScreenTest {
    private val instrumentation = InstrumentationRegistry.getInstrumentation()
    private val app = instrumentation.targetContext.applicationContext as OnionHopApp
    private var activity: Activity? = null

    @After
    fun showOwnIconAndClose() = instrumentation.runOnMainSync {
        app.changeLook(AppLook.ONIONHOP)
        activity?.finishAndRemoveTask()
    }

    @Test
    fun theAppStaysOpenAndItsOwnIconGoesWhenTheUserLeaves() {
        app.startActivity(app.openAppIntent())
        waitUntil("the app is open") { inStage(Stage.RESUMED).also { activity = it } != null }

        instrumentation.runOnMainSync { app.changeLook(AppLook.NOTES) }
        SystemClock.sleep(TIME_FOR_ANDROID_TO_CLOSE_IT)
        assertEquals(activity, inStage(Stage.RESUMED))
        assertTrue(app.packageManager.getComponentEnabledSetting(ownIcon) != COMPONENT_ENABLED_STATE_DISABLED)

        UiDevice.getInstance(instrumentation).pressHome()
        waitUntil("our own icon is gone") {
            app.packageManager.getComponentEnabledSetting(ownIcon) == COMPONENT_ENABLED_STATE_DISABLED
        }
        // This is why the icon has to wait. If Android stops doing it, the waiting can go.
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            waitUntil("Android has closed the app") { activity!!.isDestroyed }
        }
    }

    private val ownIcon = ComponentName(app, AppLook.ONIONHOP.alias)

    private fun inStage(stage: Stage): Activity? {
        var found: Activity? = null
        instrumentation.runOnMainSync {
            found = ActivityLifecycleMonitorRegistry.getInstance().getActivitiesInStage(stage).find { it is AppActivity }
        }
        return found
    }

    private fun waitUntil(what: String, isSo: () -> Boolean) {
        val end = SystemClock.elapsedRealtime() + 20_000
        while (!isSo()) {
            assertTrue("Not in 20 seconds: $what", SystemClock.elapsedRealtime() < end)
            SystemClock.sleep(200)
        }
    }

    private companion object {
        /** Android tells itself about a changed icon after one second. */
        const val TIME_FOR_ANDROID_TO_CLOSE_IT = 5_000L
    }
}
