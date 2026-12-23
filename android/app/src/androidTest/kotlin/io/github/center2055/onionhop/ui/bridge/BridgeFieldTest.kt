package io.github.center2055.onionhop.ui.bridge

import android.view.View
import android.view.inputmethod.EditorInfo
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.test.hasSetTextAction
import androidx.compose.ui.test.junit4.v2.createComposeRule
import androidx.compose.ui.test.performClick
import androidx.test.ext.junit.runners.AndroidJUnit4
import io.github.center2055.onionhop.ui.theme.OnionHopTheme
import org.junit.Assert.assertNotEquals
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith

@RunWith(AndroidJUnit4::class)
class BridgeFieldTest {
    @get:Rule
    val rule = createComposeRule()

    /** Asks the way Android does when it connects the keyboard to the field. */
    @Test
    fun theKeyboardIsAskedNotToLearn() {
        lateinit var view: View
        rule.setContent {
            view = LocalView.current
            OnionHopTheme { BridgeField("", {}, emptyList()) }
        }
        rule.onNode(hasSetTextAction()).performClick()
        val info = EditorInfo()
        rule.waitUntil(5_000) { rule.runOnUiThread { view.onCreateInputConnection(info) } != null }
        assertNotEquals(0, info.imeOptions and EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING)
    }
}
