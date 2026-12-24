package io.github.center2055.onionhop.gallery

import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.padding
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.rememberGraphicsLayer
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.SemanticsActions
import androidx.compose.ui.test.SemanticsMatcher
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.text.TextLayoutResult
import androidx.test.ext.junit.runners.AndroidJUnit4
import io.github.center2055.onionhop.ui.bridge.ScanKind
import io.github.center2055.onionhop.ui.components.ChoiceButtons
import io.github.center2055.onionhop.ui.theme.OnionHopTheme
import io.github.center2055.onionhop.ui.theme.Spacing
import java.util.Locale
import org.junit.Assert.assertEquals
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith

/** The kinds of bridges stand side by side where they fit, and have to be readable on every phone. */
@RunWith(AndroidJUnit4::class)
class ScanKindsTest {
    @get:Rule
    val rule = createComposeRule()

    @Test
    fun noKindIsCut() {
        val frames = listOf("en", "de", "ru", "es", "fa").map(Locale::forLanguageTag).flatMap { locale ->
            listOf(320, 360, 412).flatMap { width ->
                listOf(1f, 1.5f, 2f).map { Frame("$locale $width $it", width, 640, fontScale = it, locale = locale) }
            }
        }
        var current by mutableStateOf(frames.first())
        rule.setContent {
            key(current) {
                FixedWindow(current, rememberGraphicsLayer()) {
                    OnionHopTheme(current.theme, dynamicColour = false) {
                        Box(Modifier.padding(horizontal = Spacing.cardMargin)) {
                            ChoiceButtons(ScanKind.entries, ScanKind.ALL, onSelect = {}) { stringResource(it.label) }
                        }
                    }
                }
            }
        }
        for (frame in frames) {
            rule.runOnUiThread { current = frame }
            rule.waitForIdle()
            val texts = shownTexts()
            assertEquals(frame.name, ScanKind.entries.size, texts.size)
            val cut = texts.filter { it.isCut() || it.multiParagraph.didExceedMaxLines }
            assertEquals(frame.name, emptyList<String>(), cut.map { it.layoutInput.text.text })
        }
    }

    private fun shownTexts(): List<TextLayoutResult> {
        val matcher = SemanticsMatcher.keyIsDefined(SemanticsActions.GetTextLayoutResult)
        val nodes = rule.onAllNodes(matcher, useUnmergedTree = true).fetchSemanticsNodes()
        return rule.runOnUiThread {
            nodes.flatMap { node -> buildList { node.config[SemanticsActions.GetTextLayoutResult].action!!(this) } }
        }
    }
}
