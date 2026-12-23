package io.github.center2055.onionhop.ui.components

import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.WindowInsetsSides
import androidx.compose.foundation.layout.calculateEndPadding
import androidx.compose.foundation.layout.calculateStartPadding
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.ime
import androidx.compose.foundation.layout.only
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawing
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.MediumFlexibleTopAppBar
import androidx.compose.material3.Scaffold
import androidx.compose.material3.SnackbarHost
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TopAppBarDefaults
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.input.nestedscroll.nestedScroll
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.coerceAtLeast
import androidx.compose.ui.unit.dp
import io.github.center2055.onionhop.ui.theme.OnionHopTheme
import io.github.center2055.onionhop.ui.theme.Spacing

/** Wide enough for a comfortable line of text. More width only makes a list harder to read. */
private val MaxContentWidth = 640.dp

/**
 * Every screen except Home: a title that shrinks when scrolling, and one centred column.
 *
 * Give the padding that [content] gets to the list as its `contentPadding`, or put it inside the scrolling column.
 * Then the list also scrolls when touched beside the column, and passes behind the system bars.
 *
 * A [notice] stays in sight below the content.
 */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun ScreenFrame(
    title: String,
    modifier: Modifier = Modifier,
    onBack: (() -> Unit)? = null,
    actions: @Composable RowScope.() -> Unit = {},
    snackbar: SnackbarHostState = remember { SnackbarHostState() },
    notice: (@Composable () -> Unit)? = null,
    content: @Composable (PaddingValues) -> Unit,
) = BoxWithConstraints(modifier) {
    val sideSpace = ((maxWidth - MaxContentWidth) / 2).coerceAtLeast(0.dp)
    val scrolling = TopAppBarDefaults.exitUntilCollapsedScrollBehavior()
    Scaffold(
        modifier = Modifier.nestedScroll(scrolling.nestedScrollConnection),
        topBar = {
            MediumFlexibleTopAppBar(
                title = { Text(title) },
                modifier = Modifier.padding(horizontal = sideSpace),
                navigationIcon = { if (onBack != null) BackButton(onBack) },
                actions = actions,
                colors = TopAppBarDefaults.topAppBarColors(
                    containerColor = MaterialTheme.colorScheme.background,
                    scrolledContainerColor = MaterialTheme.colorScheme.background,
                ),
                scrollBehavior = scrolling,
            )
        },
        // While somebody types, the space above the keyboard belongs to the text field.
        bottomBar = {
            if (notice != null && !isKeyboardOpen()) {
                NoticeBar(sideSpace + Spacing.cardMargin, maxHeight = this@BoxWithConstraints.maxHeight * MAX_NOTICE_SHARE, notice)
            }
        },
        snackbarHost = { SnackbarHost(snackbar) },
        contentWindowInsets = WindowInsets.safeDrawing,
    ) { bars ->
        // Lists end above a notice and the keyboard, so that a text field scrolls into view when people tap it.
        val isCovered = notice != null || isKeyboardOpen()
        val covered = if (isCovered) bars.calculateBottomPadding() else 0.dp
        Box(Modifier.padding(bottom = covered)) { content(bars.plusSides(sideSpace + Spacing.cardMargin, covered)) }
    }
}

@Composable
private fun isKeyboardOpen(): Boolean = WindowInsets.ime.getBottom(LocalDensity.current) > 0

/** With large text a notice could otherwise take the whole screen. */
private const val MAX_NOTICE_SHARE = 0.4f

/** In the colour of the cards, on which a quiet button stands out in light and dark. The line keeps it apart from them. */
@Composable
private fun NoticeBar(sideSpace: Dp, maxHeight: Dp, notice: @Composable () -> Unit) =
    Surface(Modifier.fillMaxWidth(), color = OnionHopTheme.colors.card) {
        HorizontalDivider()
        Box(
            Modifier
                .windowInsetsPadding(WindowInsets.safeDrawing.only(WindowInsetsSides.Horizontal + WindowInsetsSides.Bottom))
                .heightIn(max = maxHeight)
                .verticalScroll(rememberScrollState())
                .padding(horizontal = sideSpace, vertical = Spacing.s),
        ) { notice() }
    }

@Composable
private fun PaddingValues.plusSides(space: Dp, covered: Dp): PaddingValues {
    val direction = LocalLayoutDirection.current
    return PaddingValues(
        start = calculateStartPadding(direction) + space,
        top = calculateTopPadding() + Spacing.s,
        end = calculateEndPadding(direction) + space,
        bottom = calculateBottomPadding() - covered + Spacing.xl,
    )
}
