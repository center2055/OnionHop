package io.github.center2055.onionhop.connect

import android.content.res.AssetManager
import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.core.bridge.readBridgeList
import io.github.center2055.onionhop.core.map.CircumventionMap
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/** The bridges and the circumvention map that come with the app. */
internal class BundledBridges(val map: CircumventionMap?, val lines: List<BridgeLine>) {
    companion object {
        suspend fun load(assets: AssetManager): BundledBridges = withContext(Dispatchers.IO) {
            fun text(name: String) = assets.open("bridges/$name").use { it.readBytes().decodeToString() }
            BundledBridges(
                map = CircumventionMap.parse(text("map.json")),
                lines = listOf("builtin.txt", "obfs4.txt", "webtunnel.txt").flatMap { readBridgeList(text(it)) },
            )
        }
    }
}
