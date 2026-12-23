package io.github.center2055.onionhop.core.update

import io.github.center2055.onionhop.core.map.decodeOrNull
import kotlinx.serialization.Serializable

/** The newest published version of the app, as android/latest.json in this repository names it. */
@Serializable
data class LatestVersion(val versionCode: Int, val versionName: String) {
    companion object {
        /** In the order to try. The second one only answers if GitHub Pages is turned on for this repository. */
        val URLS = listOf(
            "https://raw.githubusercontent.com/center2055/OnionHop/master/android/latest.json",
            "https://center2055.github.io/OnionHop/android/latest.json",
        )

        /** The name ends up on the screen, so nothing but a version gets through, and above all no link. */
        private val VERSION_NAME = Regex("[0-9A-Za-z.-]{1,20}")

        /** Null if [json] is anything else, such as the error page of a server. */
        fun parse(json: String): LatestVersion? = decodeOrNull<LatestVersion>(json)
            ?.takeIf { it.versionCode > 0 && VERSION_NAME.matches(it.versionName) }
    }
}
