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
 * Android asks the user whether to add the tile. Call it while the app is visible. If the tile is there already,
 * Android shows nothing and [onAlreadyAdded] should tell the user.
 */
@RequiresApi(Build.VERSION_CODES.TIRAMISU)
fun offerTile(context: Context, onAlreadyAdded: () -> Unit) =
    context.getSystemService(StatusBarManager::class.java).requestAddTileService(
        ComponentName(context, ConnectionTile::class.java),
        context.getString(R.string.app_name),
        Icon.createWithResource(context, R.drawable.ic_stat_onion),
        context.mainExecutor,
    ) { result -> if (result == StatusBarManager.TILE_ADD_REQUEST_RESULT_TILE_ALREADY_ADDED) onAlreadyAdded() }
