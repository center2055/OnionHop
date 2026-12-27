package io.github.center2055.onionhop.gallery

import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.rememberGraphicsLayer
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.SemanticsActions
import androidx.compose.ui.test.SemanticsMatcher
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.text.TextLayoutResult
import androidx.test.ext.junit.runners.AndroidJUnit4
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.ui.bridge.ScanKind
import io.github.center2055.onionhop.ui.bridge.bridgeHint
import io.github.center2055.onionhop.ui.components.CheckRow
import io.github.center2055.onionhop.ui.components.ChoiceButtons
import io.github.center2055.onionhop.ui.components.RowPosition
import io.github.center2055.onionhop.ui.theme.OnionHopTheme
import io.github.center2055.onionhop.ui.theme.Spacing
import java.util.Locale
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith

/** What vanilla bridges brought along has to be readable on every phone. */
@RunWith(AndroidJUnit4::class)
class VanillaFitsTest {
    @get:Rule
    val rule = createComposeRule()

    /** The kinds stand side by side where they fit. */
    @Test
    fun noKindIsCut() = inEveryFrame(
        "en", "de", "ru", "es", "fa",
        content = { ChoiceButtons(ScanKind.entries, ScanKind.ALL, onSelect = {}) { stringResource(it.label) } },
    ) { frame, texts ->
        assertEquals(frame, ScanKind.entries.size, texts.size)
        val cut = texts.filter { it.isCut() || it.multiParagraph.didExceedMaxLines }
        assertEquals(frame, emptyList<String>(), cut.map { it.layoutInput.text.text })
    }

    /**
     * Below a bridge of the user, where a tick box and a button leave the least room. Without Chinese, which has no
     * spaces.
     */
    @Test
    fun theWarningBreaksOnlyBetweenWords() = inEveryFrame(
        "en", "de", "ru", "es", "fr", "tr", "ar", "fa",
        content = {
            CheckRow(
                title = "192.0.2.13:9001", checked = true, onCheckedChange = {}, RowPosition.Single,
                hint = bridgeHint(vanilla(13), answered = null),
                trailing = { IconButton({}) { Icon(painterResource(R.drawable.ic_edit), contentDescription = null) } },
            )
        },
    ) { frame, texts ->
        assertFalse(frame, texts.single { "Tor" in it.layoutInput.text }.breaksInsideAWord())
    }

    private fun inEveryFrame(
        vararg languages: String,
        content: @Composable () -> Unit,
        check: (frame: String, texts: List<TextLayoutResult>) -> Unit,
    ) {
        val frames = languages.map(Locale::forLanguageTag).flatMap { locale ->
            listOf(320, 360, 412).flatMap { width ->
                listOf(1f, 1.5f, 2f).map { Frame("$locale $width $it", width, 640, fontScale = it, locale = locale) }
            }
        }
        var current by mutableStateOf(frames.first())
        rule.setContent {
            key(current) {
                FixedWindow(current, rememberGraphicsLayer()) {
                    OnionHopTheme(current.theme, dynamicColour = false) {
                        Box(Modifier.padding(horizontal = Spacing.cardMargin)) { content() }
                    }
                }
            }
        }
        for (frame in frames) {
            rule.runOnUiThread { current = frame }
            rule.waitForIdle()
            check(frame.name, shownTexts())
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
