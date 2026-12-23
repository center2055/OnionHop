package io.github.center2055.onionhop.ui.bridge

import android.view.inputmethod.EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING
import androidx.compose.runtime.Composable
import androidx.compose.ui.ExperimentalComposeUiApi
import androidx.compose.ui.platform.InterceptPlatformTextInput
import androidx.compose.ui.platform.PlatformTextInputInterceptor
import androidx.compose.ui.platform.PlatformTextInputMethodRequest

/**
 * Asks the keyboard not to remember what is typed into the fields in [content], such as bridges, which should stay
 * secret. Keyboards may ignore that, so no text of the app may promise it.
 */
@OptIn(ExperimentalComposeUiApi::class)
@Composable
internal fun PrivateKeyboard(content: @Composable () -> Unit) = InterceptPlatformTextInput(AskNotToLearn, content)

/** One object for all, because Compose starts the keyboard again whenever it gets another one. */
@OptIn(ExperimentalComposeUiApi::class)
private val AskNotToLearn = PlatformTextInputInterceptor { request, nextHandler ->
    nextHandler.startInputMethod(
        PlatformTextInputMethodRequest { info ->
            request.createInputConnection(info).also {
                info.imeOptions = info.imeOptions or IME_FLAG_NO_PERSONALIZED_LEARNING
            }
        },
    )
}
