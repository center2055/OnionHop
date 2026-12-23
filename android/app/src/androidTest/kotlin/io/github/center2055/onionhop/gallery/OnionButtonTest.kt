package io.github.center2055.onionhop.gallery

import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.graphics.rememberGraphicsLayer
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.SemanticsActions
import androidx.compose.ui.semantics.SemanticsProperties
import androidx.compose.ui.semantics.getOrNull
import androidx.compose.ui.test.SemanticsMatcher
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.text.TextLayoutResult
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import io.github.center2055.onionhop.ConnectionState
import io.github.center2055.onionhop.ui.home.HomeButton
import io.github.center2055.onionhop.ui.home.OnionButton
import io.github.center2055.onionhop.ui.home.bulbLook
import io.github.center2055.onionhop.ui.theme.OnionHopTheme
import java.util.Locale
import org.junit.Assert.assertEquals
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith

/** The round button of Home is the only way to connect, so everybody has to find it and read its word. */
@RunWith(AndroidJUnit4::class)
class OnionButtonTest {
    @get:Rule
    val rule = createComposeRule()

    private val languages = listOf("en", "de", "es", "fr", "tr", "ru", "ar", "fa", "zh-CN")
    private val phones = listOf(Frame.Short, Frame("narrow-large-text", 320, 640, fontScale = 2f))

    /** In the smallest circle that the button allows. */
    @Test
    fun theWordIsNeverCut() {
        val cases = languages.flatMap { tag ->
            phones.flatMap { phone ->
                HomeButton.entries.map { it to phone.copy(locale = Locale.forLanguageTag(tag)) }
            }
        }
        var current by mutableStateOf(cases.first())
        rule.setContent {
            val (button, frame) = current
            key(current) {
                FixedWindow(frame, rememberGraphicsLayer()) {
                    OnionHopTheme(frame.theme, dynamicColour = false) {
                        OnionButton(button, bulbLook(ConnectionState.Off), onClick = {})
                    }
                }
            }
        }
        val damaged = cases.filter { case ->
            rule.runOnUiThread { current = case }
            rule.waitForIdle()
            shownText().let { it.isCut() || it.breaksInsideAWord() }
        }
        assertEquals(emptyList<Pair<HomeButton, Frame>>(), damaged)
    }

    @Test
    fun everyStateHasOneButtonNamedAfterWhatItDoes() {
        val resources = InstrumentationRegistry.getInstrumentation().targetContext.resources
        val names = HomeButton.entries.associate { resources.getString(it.label) to resources.getString(it.clickLabel) }
        val states = shots.filter { it.name.startsWith("home-") && it.name !in setOf("home-first-run", "home-route") }
        var current by mutableStateOf(states.first())
        rule.mainClock.autoAdvance = false
        rule.setContent {
            val shot = current
            key(shot) { FixedWindow(Frame.All.first(), rememberGraphicsLayer()) { ShownScreen(shot, Frame.All.first().theme) } }
        }
        for (shot in states) {
            rule.runOnUiThread { current = shot }
            rule.mainClock.advanceTimeBy(1_000)
            val button = rule.onNode(
                SemanticsMatcher("does what the round button does") {
                    it.config.getOrNull(SemanticsActions.OnClick)?.label in names.values
                },
            ).fetchSemanticsNode(shot.name).config
            assertEquals(shot.name, Role.Button, button[SemanticsProperties.Role])
            val word = button[SemanticsProperties.Text].single().text
            assertEquals(shot.name, names[word], button[SemanticsActions.OnClick].label)
        }
    }

    private fun shownText(): TextLayoutResult {
        val matcher = SemanticsMatcher.keyIsDefined(SemanticsActions.GetTextLayoutResult)
        val node = rule.onNode(matcher, useUnmergedTree = true).fetchSemanticsNode()
        return rule.runOnUiThread {
            buildList { node.config[SemanticsActions.GetTextLayoutResult].action!!(this) }.single()
        }
    }

    /** Compose's own hasVisualOverflow compares with the width that was allowed, so it is true for every short word. */
    private fun TextLayoutResult.isCut(): Boolean = multiParagraph.height > size.height + ROUNDING ||
        (0 until lineCount).any { getLineRight(it) - getLineLeft(it) > size.width + ROUNDING }

    private fun TextLayoutResult.breaksInsideAWord(): Boolean = (0 until lineCount - 1).any { line ->
        val end = getLineEnd(line)
        val text = layoutInput.text
        !text[end - 1].isWhitespace() && !text[end].isWhitespace()
    }

    private companion object {
        const val ROUNDING = 1f
    }
}
