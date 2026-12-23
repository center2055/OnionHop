package io.github.center2055.onionhop.look

import android.os.Build
import android.os.SystemClock
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.lifecycle.ViewModel

/**
 * From Android 15 on, the system's question for a fingerprint or a face can show the icon and the name from the manifest.
 * No app can change that, whatever look the user has chosen.
 */
internal fun lockQuestionNamesApp(sdk: Int = Build.VERSION.SDK_INT): Boolean = sdk >= Build.VERSION_CODES.VANILLA_ICE_CREAM

/** Otherwise people have to tap first, so that a curious tap on the neutral icon does not bring up our name. */
internal fun AppLook.asksForLockAtOnce(sdk: Int = Build.VERSION.SDK_INT): Boolean = !isHidden || !lockQuestionNamesApp(sdk)

/**
 * Keeps the screens closed until somebody has confirmed the screen lock of the phone. It lives as long as the activity,
 * also when that starts again because the phone was turned or the language changed. A new process begins closed.
 *
 * It only knows about the screens. The connection goes on whatever happens here.
 */
class AppLock(private val now: () -> Long = SystemClock::elapsedRealtime) : ViewModel() {
    private enum class State { CLOSED, ASKING, NOT_CONFIRMED, OPEN }

    private var state by mutableStateOf(State.CLOSED)
    private var leftForOtherAppAt: Long? = null

    val isOpen: Boolean get() = state == State.OPEN

    /** Then the user will come back, and what they see belongs to the app's own task. */
    var hasOpenedOtherApp = false
        private set

    /**
     * The app is in front. True if Android should ask for the screen lock now, once each time somebody comes to the app.
     * If the lock is not [isNeeded], the app counts as open, so that turning the lock on does not close it at once.
     */
    fun shown(isNeeded: Boolean): Boolean {
        hasOpenedOtherApp = false
        if (!isNeeded) state = State.OPEN
        return state == State.CLOSED
    }

    fun asking() {
        state = State.ASKING
    }

    fun answered(confirmed: Boolean) {
        state = if (confirmed) State.OPEN else State.NOT_CONFIRMED
    }

    /** The app itself has just opened something else, such as the browser, Android's settings or its VPN question. */
    fun openedOtherApp() {
        hasOpenedOtherApp = true
    }

    /** The app is out of sight. While Android asks for the screen lock, that is no reason to ask once more. */
    fun left() {
        when {
            state == State.ASKING -> Unit
            state == State.OPEN && hasOpenedOtherApp -> leftForOtherAppAt = now()
            else -> state = State.CLOSED
        }
    }

    fun cameBack() {
        val leftAt = leftForOtherAppAt ?: return
        leftForOtherAppAt = null
        if (now() - leftAt > OTHER_APP_MILLIS) state = State.CLOSED
    }

    private companion object {
        /** Enough for a look at the browser or for a switch in Android's settings. */
        const val OTHER_APP_MILLIS = 60_000L
    }
}
