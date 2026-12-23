package io.github.center2055.onionhop.ui.components

import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.Text
import androidx.compose.material3.TextField
import androidx.compose.material3.TextFieldDefaults
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.input.ImeAction
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.ui.theme.OnionHopTheme

/** Filters a list while the user types. [hint] says what can be found, such as "Search apps". */
@Composable
fun SearchField(query: String, onQueryChange: (String) -> Unit, hint: String, modifier: Modifier = Modifier) = TextField(
    value = query,
    onValueChange = onQueryChange,
    modifier = modifier.fillMaxWidth(),
    placeholder = { Text(hint) },
    leadingIcon = { Icon(painterResource(R.drawable.ic_search), contentDescription = null) },
    trailingIcon = {
        if (query.isNotEmpty()) {
            IconButton(onClick = { onQueryChange("") }) {
                Icon(painterResource(R.drawable.ic_close), stringResource(R.string.clear_search))
            }
        }
    },
    keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search),
    singleLine = true,
    shape = CircleShape,
    colors = TextFieldDefaults.colors(
        focusedContainerColor = OnionHopTheme.colors.card,
        unfocusedContainerColor = OnionHopTheme.colors.card,
        focusedIndicatorColor = Color.Transparent,
        unfocusedIndicatorColor = Color.Transparent,
    ),
)
