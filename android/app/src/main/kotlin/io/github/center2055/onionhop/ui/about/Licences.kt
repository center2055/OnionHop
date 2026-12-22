package io.github.center2055.onionhop.ui.about

import android.content.res.AssetManager
import androidx.annotation.StringRes
import io.github.center2055.onionhop.R
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/** Something the app is built with. The names of projects are the same in every language; [part] says what the rest is. */
internal enum class Licence(val project: String, val licence: String, val file: String, @StringRes val part: Int? = null) {
    ONIONHOP("OnionHop", "GPL-3.0-or-later", "onionhop.txt"),
    TOR("Tor", "BSD-3-Clause", "tor/tor.txt"),
    LYREBIRD("lyrebird", "BSD, MIT, Apache-2.0, CC0-1.0", "tor/lyrebird.txt"),
    HEV("hev-socks5-tunnel", "MIT, BSD-3-Clause", "hev.txt"),
    OPENSSL("OpenSSL", "Apache-2.0", "tor/openssl.txt"),
    LIBEVENT("libevent", "BSD-3-Clause", "tor/libevent.txt"),
    ZLIB("zlib", "Zlib", "tor/zlib.txt"),
    ZSTD("Zstandard", "BSD-3-Clause", "tor/zstd-bsd.txt"),
    LIBRARIES("AndroidX, Kotlin, OkHttp", "Apache-2.0", "apache-2.0.txt", R.string.licences_libraries),
    GEOIP("IPFire Location", "CC BY-SA 4.0", "geoip.txt", R.string.licences_geoip),
    ONEST("Onest", "OFL-1.1", "onest.txt", R.string.licences_font),
    VAZIRMATN("Vazirmatn", "OFL-1.1", "vazirmatn.txt", R.string.licences_font),
}

/** In paragraphs, because one of the texts is far too long to be laid out at once. */
internal suspend fun Licence.load(assets: AssetManager): List<String> = withContext(Dispatchers.IO) {
    paragraphs(assets.open("licenses/$file").use { it.readBytes().decodeToString() })
}

internal fun paragraphs(text: String): List<String> =
    text.split(BLANK_LINES).map(String::trimEnd).filter(String::isNotBlank)

private val BLANK_LINES = Regex("\\r?\\n(?:[ \\t]*\\r?\\n)+")
