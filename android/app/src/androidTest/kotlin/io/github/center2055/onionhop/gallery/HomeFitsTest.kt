package io.github.center2055.onionhop.gallery

import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.graphics.rememberGraphicsLayer
import androidx.compose.ui.semantics.SemanticsProperties
import androidx.compose.ui.semantics.getOrNull
import androidx.compose.ui.test.SemanticsMatcher
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.test.ext.junit.runners.AndroidJUnit4
import org.junit.Assert.assertEquals
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith

/** Nobody should have to scroll on Home in the usual states, not even on a short phone and with long words. */
@RunWith(AndroidJUnit4::class)
class HomeFitsTest {
    @get:Rule
    val rule = createComposeRule()

    @Test
    fun homeFitsOnAShortPhone() {
        val names = setOf(
            "home-off", "home-connecting", "home-checking", "home-connected",
            "home-connected-private-dns", "home-connected-new-version",
        )
        val usual = shots.filter { it.name in names }
        assertEquals(names.size, usual.size)
        var current by mutableStateOf(usual.first())
        rule.mainClock.autoAdvance = false
        rule.setContent {
            val shot = current
            key(shot) { FixedWindow(Frame.Short, rememberGraphicsLayer()) { ShownScreen(shot, Frame.Short.theme) } }
        }
        val tooLong = usual.associate { shot ->
            rule.runOnUiThread { current = shot }
            rule.mainClock.advanceTimeBy(3_000)
            shot.name to pixelsToScroll()
        }.filterValues { it > 0f }
        assertEquals(emptyMap<String, Float>(), tooLong)
    }

    private fun pixelsToScroll(): Float {
        val scrolls = SemanticsMatcher.keyIsDefined(SemanticsProperties.VerticalScrollAxisRange)
        return rule.onAllNodes(scrolls).fetchSemanticsNodes()
            .maxOf { it.config.getOrNull(SemanticsProperties.VerticalScrollAxisRange)!!.maxValue() }
    }
}
