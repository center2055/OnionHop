package io.github.center2055.onionhop.ui.components

import android.content.res.Configuration
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.padding
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.tooling.preview.Preview
import io.github.center2055.onionhop.ui.theme.OnionHopTheme

@Preview(name = "Light", heightDp = 900)
@Preview(name = "Dark", heightDp = 900, uiMode = Configuration.UI_MODE_NIGHT_YES)
@Preview(name = "Large text", heightDp = 1400, fontScale = 2f)
@Preview(name = "Right to left", heightDp = 900, locale = "fa")
@Preview(name = "MuMu", widthDp = 1138, heightDp = 640)
@Composable
private fun ComponentsPreview() = OnionHopTheme {
    ScreenFrame("Components", onBack = {}) { padding ->
        Column(Modifier.padding(padding), verticalArrangement = Arrangement.spacedBy(RowGap)) {
            SearchField("", {}, "Search countries")
            SectionHeader("Connection")
            LinkRow("Automatic", {}, RowPosition(0, 3), label = "Bridge")
            SwitchRow("Home network", true, {}, RowPosition(1, 3), hint = "Printers stay reachable.")
            LinkRow("About", {}, RowPosition(2, 3))
            SectionHeader("Theme")
            ChoiceRow("System", true, {}, RowPosition(0, 2))
            ChoiceRow("Dark", false, {}, RowPosition(1, 2))
            EmptyState("No bridges yet.") { QuietButton("Paste", {}) }
            MainButton("Connect", {})
        }
    }
}
