package io.github.center2055.onionhop.gallery

import android.content.res.Configuration
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.graphics.rememberGraphicsLayer
import androidx.compose.ui.semantics.SemanticsActions
import androidx.compose.ui.semantics.getOrNull
import androidx.compose.ui.test.SemanticsMatcher
import androidx.compose.ui.test.hasClickAction
import androidx.compose.ui.test.hasText
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import io.github.center2055.onionhop.AppScope
import io.github.center2055.onionhop.ConnectionState
import io.github.center2055.onionhop.ExitInfo
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.core.Bootstrap
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.ui.home.HomeButton
import io.github.center2055.onionhop.ui.theme.OnionHopTheme
import java.util.Locale
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith

/** Whoever connects looks at the button, so neither it nor the line with the bridge below it may jump. */
@RunWith(AndroidJUnit4::class)
class HomeStaysTest {
    @get:Rule
    val rule = createComposeRule()

    private val context = InstrumentationRegistry.getInstrumentation().targetContext
    private val connected =
        ConnectionState.Connected(Long.MAX_VALUE, Transport.OBFS4, exit = null, AppScope.All)
    private val states = mapOf(
        "off" to ConnectionState.Off,
        "preparing" to ConnectionState.Preparing(holdsTraffic = false),
        "connecting" to ConnectionState.Connecting(
            Transport.OBFS4, attempt = 1, attempts = 1, Bootstrap(46, "loading_descriptors"), lastFailure = null,
            holdsTraffic = false,
        ),
        "checking" to ConnectionState.Checking(Transport.OBFS4, holdsTraffic = false),
        "connected" to connected,
        "connected, with the exit" to connected.copy(exit = ExitInfo("192.0.2.7", "us")),
        "connected, long address" to connected.copy(exit = ExitInfo("2001:db8:47:2cd:e8aa:2ff:fe0b:5d3b", "us")),
        "disconnecting" to ConnectionState.Disconnecting,
        "off again" to ConnectionState.Off,
    )

    /** What the bars of the phone and of the app leave over for Home. */
    @Test
    fun onPhones() {
        staysIn(
            Frame("360 x 800", 360, 688), Frame("393 x 873", 393, 765), Frame("412 x 892", 412, 804),
            Frame("long", 393, 1000), Frame("narrow", 320, 640),
        )
    }

    @Test
    fun onACommonPhoneInEveryLanguage() {
        staysIn(*everyLanguage(Frame("360 x 800", 360, 688)))
    }

    @Test
    fun onAShortPhoneInEveryLanguage() {
        staysIn(*everyLanguage(Frame("360 x 640", 360, 552)))
    }

    @Test
    fun inWideWindows() {
        // At the edge it would start at 50 dp in the first one, below the name of the app, and at 0 in the other.
        val least = mapOf(Frame("wide", 1138, 640) to 100, Frame("on its side", 800, 360) to 24)
        val places = staysIn(*least.keys.toTypedArray(), withBridge = false)
        for ((frame, atLeast) in least) {
            val above = places.getValue(frame.name).button.top / 2
            assertTrue("${frame.name}: the button is at the edge, $above dp", above > atLeast)
        }
    }

    private data class Places(val button: Rect, val bridge: Float?)

    private fun everyLanguage(frame: Frame) = listOf("en", "de", "es", "fr", "tr", "ru", "ar", "fa", "zh-CN")
        .map { frame.copy(name = "${frame.name} $it", locale = Locale.forLanguageTag(it)) }.toTypedArray()

    /** Returns the places in each frame. */
    private fun staysIn(vararg frames: Frame, withBridge: Boolean = true): Map<String, Places> {
        var frame by mutableStateOf(frames.first())
        var state by mutableStateOf<ConnectionState>(ConnectionState.Off)
        rule.mainClock.autoAdvance = false
        rule.setContent {
            key(frame) {
                FixedWindow(frame, rememberGraphicsLayer()) {
                    OnionHopTheme(frame.theme, dynamicColour = false) {
                        HomeIn(state, Settings(firstRunDone = true, tileOffered = true))
                    }
                }
            }
        }
        val places = frames.associate { next ->
            rule.runOnUiThread { frame = next }
            next.name to states.mapValues { (_, now) ->
                rule.runOnUiThread { state = now }
                rule.mainClock.advanceTimeBy(1_500)
                placesIn(next.locale, withBridge)
            }
        }
        val moved = places.filterValues { it.values.distinct().size > 1 }
        assertEquals(emptyMap<String, Map<String, Places>>(), moved)
        return places.mapValues { (_, all) -> all.getValue("off") }
    }

    private fun placesIn(locale: Locale, withBridge: Boolean): Places {
        val resources = context.createConfigurationContext(
            Configuration(context.resources.configuration).apply { setLocale(locale) },
        ).resources
        val names = HomeButton.entries.map { resources.getString(it.clickLabel) }
        val button = SemanticsMatcher("is the round button") { it.config.getOrNull(SemanticsActions.OnClick)?.label in names }
        val bridge = hasText(resources.getString(R.string.home_bridge)) and hasClickAction()
        return Places(boundsOf(button), if (withBridge) boundsOf(bridge).top else null)
    }

    private fun boundsOf(matcher: SemanticsMatcher): Rect = rule.onNode(matcher).fetchSemanticsNode().boundsInRoot
}
