package io.github.center2055.onionhop.tile

import android.app.StatusBarManager
import android.content.ComponentName
import android.content.Context
import android.graphics.drawable.Icon
import android.os.Build
import androidx.annotation.ChecksSdkIntAtLeast
import androidx.annotation.RequiresApi
import io.github.center2055.onionhop.R

/** Before Android 13 people can only add the tile themselves, by editing their Quick Settings. */
@ChecksSdkIntAtLeast(api = Build.VERSION_CODES.TIRAMISU)
fun canOfferTile(): Boolean = Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU

/**
 * Android asks the user whether to add the tile. Call it while the app is visible. If Android shows nothing,
 * [onNothingShown] gets a text that tells why.
 */
@RequiresApi(Build.VERSION_CODES.TIRAMISU)
fun offerTile(context: Context, onNothingShown: (text: Int) -> Unit) =
    context.getSystemService(StatusBarManager::class.java).requestAddTileService(
        ComponentName(context, ConnectionTile::class.java),
        context.getString(R.string.app_name),
        Icon.createWithResource(context, R.drawable.ic_stat_onion),
        context.mainExecutor,
    ) { result ->
        when (result) {
            StatusBarManager.TILE_ADD_REQUEST_RESULT_TILE_ADDED,
            StatusBarManager.TILE_ADD_REQUEST_RESULT_TILE_NOT_ADDED,
            -> Unit
            StatusBarManager.TILE_ADD_REQUEST_RESULT_TILE_ALREADY_ADDED -> onNothingShown(R.string.tile_already_added)
            else -> onNothingShown(R.string.tile_not_possible)
        }
    }
