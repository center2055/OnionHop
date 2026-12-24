package io.github.center2055.onionhop.gallery

import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.graphics.rememberGraphicsLayer
import androidx.compose.ui.semantics.SemanticsActions
import androidx.compose.ui.semantics.SemanticsProperties
import androidx.compose.ui.semantics.getOrNull
import androidx.compose.ui.test.SemanticsMatcher
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.text.TextLayoutResult
import androidx.test.ext.junit.runners.AndroidJUnit4
import io.github.center2055.onionhop.ui.home.HomeRow
import io.github.center2055.onionhop.ui.home.HomeRows
import io.github.center2055.onionhop.ui.home.NextStep
import io.github.center2055.onionhop.ui.theme.OnionHopTheme
import java.util.Locale
import org.junit.Assert.assertEquals
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith

/** Nobody should have to scroll on Home in the usual states, not even on a short phone and with long words. */
@RunWith(AndroidJUnit4::class)
class HomeFitsTest {
    @get:Rule
    val rule = createComposeRule()

    private val languages = listOf("en", "de", "es", "fr", "tr", "ru", "ar", "fa", "zh-CN")
    private val notices = listOf(HomeRow.Step(NextStep.PRIVATE_DNS), HomeRow.NewVersion(newVersion))

    @Test
    fun homeFitsOnAShortPhone() {
        val names = setOf(
            "home-off", "home-connecting", "home-checking", "home-connected", "home-connected-first-time",
            "home-connected-new-version", "home-private-dns-blocks",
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

    @Test
    fun connectedFitsInEveryLanguage() = fitsInEveryLanguage("home-connected")

    /** With the longer one of the two texts. */
    @Test
    fun blockedNamesFitInEveryLanguage() = fitsInEveryLanguage("home-private-dns-blocks-some")

    private fun fitsInEveryLanguage(name: String) {
        val shot = shots.single { it.name == name }
        var language by mutableStateOf(languages.first())
        rule.mainClock.autoAdvance = false
        rule.setContent {
            val frame = Frame.Short.copy(locale = Locale.forLanguageTag(language))
            key(language) { FixedWindow(frame, rememberGraphicsLayer()) { ShownScreen(shot, frame.theme) } }
        }
        val tooLong = languages.associateWith { tag ->
            rule.runOnUiThread { language = tag }
            rule.mainClock.advanceTimeBy(3_000)
            pixelsToScroll()
        }.filterValues { it > 0f }
        assertEquals(emptyMap<String, Float>(), tooLong)
    }

    /** A second line would push Home over the edge of a short phone. */
    @Test
    fun noticesTakeOneLineInEveryLanguage() {
        var language by mutableStateOf(languages.first())
        rule.setContent {
            val frame = Frame.Short.copy(locale = Locale.forLanguageTag(language))
            key(language) {
                FixedWindow(frame, rememberGraphicsLayer()) {
                    OnionHopTheme(frame.theme, dynamicColour = false) {
                        HomeRows(notices, route = emptyList(), onOpen = {}, onDismiss = {})
                    }
                }
            }
        }
        val wrapped = languages.flatMap { tag ->
            rule.runOnUiThread { language = tag }
            rule.waitForIdle()
            val texts = shownTexts()
            assertEquals("texts in $tag", 2 * notices.size, texts.size)
            texts.filter { it.lineCount > 1 }.map { "$tag: ${it.layoutInput.text}" }
        }
        assertEquals(emptyList<String>(), wrapped)
    }

    private fun shownTexts(): List<TextLayoutResult> {
        val texts = SemanticsMatcher.keyIsDefined(SemanticsActions.GetTextLayoutResult)
        val nodes = rule.onAllNodes(texts, useUnmergedTree = true).fetchSemanticsNodes()
        return rule.runOnUiThread {
            buildList { nodes.forEach { it.config[SemanticsActions.GetTextLayoutResult].action!!(this) } }
        }
    }

    private fun pixelsToScroll(): Float {
        val scrolls = SemanticsMatcher.keyIsDefined(SemanticsProperties.VerticalScrollAxisRange)
        return rule.onAllNodes(scrolls).fetchSemanticsNodes()
            .maxOf { it.config.getOrNull(SemanticsProperties.VerticalScrollAxisRange)!!.maxValue() }
    }
}
