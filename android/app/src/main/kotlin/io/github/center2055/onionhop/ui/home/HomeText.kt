package io.github.center2055.onionhop.ui.home

import android.icu.text.NumberFormat
import android.os.Build
import androidx.annotation.PluralsRes
import androidx.annotation.StringRes
import androidx.compose.runtime.Composable
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.res.pluralStringResource
import androidx.compose.ui.res.stringResource
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.label
import java.util.Locale

/** A text of [HomeUi], still without a language. */
internal sealed interface HomeText {
    data class Words(@StringRes val id: Int, val parts: List<Part> = emptyList()) : HomeText {
        constructor(@StringRes id: Int, vararg parts: Part) : this(id, parts.asList())
    }

    data class Count(@PluralsRes val id: Int, val count: Int) : HomeText

    /** What a place in the text is filled with. */
    sealed interface Part {
        data class Way(val transport: Transport) : Part
        data class Percent(val value: Int) : Part
        data class Number(val value: Int) : Part

        /** The kind of processor that the app file has to fit. */
        data object Processor : Part
    }
}

@Composable
internal fun HomeText.read(): String = when (this) {
    is HomeText.Count -> pluralStringResource(id, count, count)
    is HomeText.Words -> {
        val values = parts.map { it.read() }
        stringResource(id, *values.toTypedArray())
    }
}

@Composable
private fun HomeText.Part.read(): Any = when (this) {
    is HomeText.Part.Way -> stringResource(transport.label)
    is HomeText.Part.Percent -> percentText(value)
    is HomeText.Part.Number -> value
    HomeText.Part.Processor -> Build.SUPPORTED_ABIS.first()
}

@Composable
internal fun percentText(percent: Int): String =
    NumberFormat.getPercentInstance(currentLocale()).format(percent / 100.0)

@Composable
internal fun currentLocale(): Locale = LocalConfiguration.current.locales[0]
