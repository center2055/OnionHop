package io.github.center2055.onionhop.tile

import android.annotation.SuppressLint
import android.app.PendingIntent
import android.content.Intent
import android.os.Build
import android.service.quicksettings.Tile
import android.service.quicksettings.TileService
import androidx.core.content.ContextCompat
import io.github.center2055.onionhop.MainActivity
import io.github.center2055.onionhop.OnionHopApp
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.vpn.countryName
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch

/**
 * The tile in the Quick Settings.
 *
 * It is not an "active" tile on purpose. Android keeps the last look of those, so after the process was ended the tile
 * would go on saying that OnionHop is connected. This way Android asks each time the user opens the Quick Settings.
 */
class ConnectionTile : TileService() {
    private val app get() = application as OnionHopApp
    private val scope = CoroutineScope(Dispatchers.Main.immediate)
    private var drawing: Job? = null

    override fun onStartListening() {
        drawing?.cancel()
        drawing = scope.launch {
            var wait = 0L
            app.connection.state.map(::tileLook).distinctUntilChanged().collectLatest {
                delay(wait)
                wait = SETTLE_MILLIS
                draw(it)
            }
        }
    }

    override fun onStopListening() {
        drawing?.cancel()
    }

    override fun onDestroy() {
        scope.cancel()
        super.onDestroy()
    }

    override fun onClick() {
        when (tileLook(app.connection.state.value).onTap) {
            TileLook.Tap.CONNECT -> if (app.vpn.connect() != null) openApp() // Android's question needs a screen
            // Nobody else who holds the locked phone should be able to turn Tor off.
            TileLook.Tap.DISCONNECT -> if (isLocked) unlockAndRun(::disconnect) else disconnect()
            TileLook.Tap.OPEN_APP -> openApp()
            TileLook.Tap.NOTHING -> Unit
        }
    }

    private fun disconnect() = app.connection.disconnect()

    private fun draw(look: TileLook) {
        val tile = qsTile ?: return
        val words = ContextCompat.getContextForLanguage(this)
        val text = look.exitCountry?.let(words::countryName) ?: words.getString(look.text)
        tile.state = if (look.isOn) Tile.STATE_ACTIVE else Tile.STATE_INACTIVE
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            tile.subtitle = text
        } else {
            tile.contentDescription = words.getString(R.string.tile_description, text)
        }
        tile.updateTile()
    }

    /** Android asks to unlock the phone first if needed. */
    @SuppressLint("StartActivityAndCollapseDeprecated") // the replacement exists only since Android 14
    private fun openApp() {
        val intent = Intent(this, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.UPSIDE_DOWN_CAKE) {
            startActivityAndCollapse(PendingIntent.getActivity(this, 0, intent, PendingIntent.FLAG_IMMUTABLE))
        } else {
            @Suppress("DEPRECATION")
            startActivityAndCollapse(intent)
        }
    }

    private companion object {
        /** Short states in between would only make the tile flicker. */
        const val SETTLE_MILLIS = 300L
    }
}
