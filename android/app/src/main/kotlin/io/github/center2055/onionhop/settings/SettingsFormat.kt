package io.github.center2055.onionhop.settings

import androidx.datastore.preferences.core.MutablePreferences
import androidx.datastore.preferences.core.Preferences
import androidx.datastore.preferences.core.booleanPreferencesKey
import androidx.datastore.preferences.core.intPreferencesKey
import androidx.datastore.preferences.core.stringPreferencesKey
import androidx.datastore.preferences.core.stringSetPreferencesKey
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.vpn.AppRule

private val COUNTRY = stringPreferencesKey("country")
private val TRANSPORT = stringPreferencesKey("transport")
private val USE_OWN_BRIDGES = booleanPreferencesKey("use_own_bridges")
private val OWN_BRIDGES = stringPreferencesKey("own_bridges")
private val CHOSEN_BRIDGES = stringSetPreferencesKey("chosen_bridges")

/** From when only one could be picked. */
private val CHOSEN_BRIDGE = stringPreferencesKey("chosen_bridge")
private val EXIT_COUNTRY = stringPreferencesKey("exit_country")
private val MODE = stringPreferencesKey("connection_mode")

/** From the first test build, when there was only a VPN switch. Read once for migration and never written again. */
private val USE_VPN = booleanPreferencesKey("use_vpn")
private val APP_RULE = stringPreferencesKey("app_rule")
private val APP_PACKAGES = stringSetPreferencesKey("app_packages")
private val LAST_ONLY_APPS = stringSetPreferencesKey("last_only_apps")
private val LAST_EXCEPT_APPS = stringSetPreferencesKey("last_except_apps")
private val ALLOW_LAN = booleanPreferencesKey("allow_lan")
private val ALLOW_LAN_PROXY = booleanPreferencesKey("allow_lan_proxy")
private val PROXY_SOCKS_PORT = intPreferencesKey("proxy_socks_port")
private val PROXY_HTTP_PORT = intPreferencesKey("proxy_http_port")
private val BLOCK_WHILE_CONNECTING = booleanPreferencesKey("block_while_connecting")
private val THEME = stringPreferencesKey("theme")
private val DYNAMIC_COLOUR = booleanPreferencesKey("dynamic_colour")
private val ASK_FOR_SCREEN_LOCK = booleanPreferencesKey("ask_for_screen_lock")
private val FIRST_RUN_DONE = booleanPreferencesKey("first_run_done")
private val TILE_OFFERED = booleanPreferencesKey("tile_offered")
private val HIDDEN_VERSION = intPreferencesKey("hidden_version")

private const val RULE_ALL = "all"
private const val RULE_ONLY = "only"
private const val RULE_EXCEPT = "except"

/** Every value that is missing or makes no sense becomes its default. */
internal fun Preferences.toSettings(): Settings {
    val default = Settings()
    val mode = ConnectionMode.entries.find { it.name == value(MODE) }
    val socksPort = value(PROXY_SOCKS_PORT) ?: default.proxySocksPort
    val httpPort = value(PROXY_HTTP_PORT) ?: default.proxyHttpPort
    val portsAreUsable = proxyPortsValid(socksPort, httpPort)
    return Settings(
        country = countryCode(COUNTRY),
        transport = Transport.entries.find { it.id == value(TRANSPORT) },
        useOwnBridges = value(USE_OWN_BRIDGES) ?: default.useOwnBridges,
        ownBridges = value(OWN_BRIDGES) ?: default.ownBridges,
        chosenBridges = value(CHOSEN_BRIDGES) ?: setOfNotNull(value(CHOSEN_BRIDGE)),
        exitCountry = countryCode(EXIT_COUNTRY),
        mode = mode ?: migrationMode ?: default.mode,
        apps = appRule(),
        lastOnlyApps = packages(LAST_ONLY_APPS),
        lastExceptApps = packages(LAST_EXCEPT_APPS),
        allowLan = value(ALLOW_LAN) ?: default.allowLan,
        allowLanProxy = value(ALLOW_LAN_PROXY) ?: default.allowLanProxy,
        proxySocksPort = if (portsAreUsable) socksPort else default.proxySocksPort,
        proxyHttpPort = if (portsAreUsable) httpPort else default.proxyHttpPort,
        blockWhileConnecting = value(BLOCK_WHILE_CONNECTING) ?: default.blockWhileConnecting,
        theme = ThemeSetting.entries.find { it.name == value(THEME) } ?: default.theme,
        dynamicColour = value(DYNAMIC_COLOUR) ?: default.dynamicColour,
        askForScreenLock = value(ASK_FOR_SCREEN_LOCK) ?: default.askForScreenLock,
        firstRunDone = value(FIRST_RUN_DONE) ?: default.firstRunDone,
        tileOffered = value(TILE_OFFERED) ?: default.tileOffered,
        hiddenVersion = value(HIDDEN_VERSION),
    )
}

internal fun MutablePreferences.write(settings: Settings) {
    clear()
    settings.country?.let { this[COUNTRY] = it }
    settings.transport?.let { this[TRANSPORT] = it.id }
    this[USE_OWN_BRIDGES] = settings.useOwnBridges
    this[OWN_BRIDGES] = settings.ownBridges
    this[CHOSEN_BRIDGES] = settings.chosenBridges
    settings.exitCountry?.let { this[EXIT_COUNTRY] = it }
    this[MODE] = settings.mode.name
    write(settings.apps)
    this[LAST_ONLY_APPS] = settings.lastOnlyApps
    this[LAST_EXCEPT_APPS] = settings.lastExceptApps
    this[ALLOW_LAN] = settings.allowLan
    this[ALLOW_LAN_PROXY] = settings.allowLanProxy
    this[PROXY_SOCKS_PORT] = settings.proxySocksPort
    this[PROXY_HTTP_PORT] = settings.proxyHttpPort
    this[BLOCK_WHILE_CONNECTING] = settings.blockWhileConnecting
    this[THEME] = settings.theme.name
    this[DYNAMIC_COLOUR] = settings.dynamicColour
    this[ASK_FOR_SCREEN_LOCK] = settings.askForScreenLock
    this[FIRST_RUN_DONE] = settings.firstRunDone
    this[TILE_OFFERED] = settings.tileOffered
    settings.hiddenVersion?.let { this[HIDDEN_VERSION] = it }
}

private fun Preferences.appRule(): AppRule = when (value(APP_RULE)) {
    RULE_ONLY -> AppRule.Only(packages(APP_PACKAGES))
    RULE_EXCEPT -> AppRule.Except(packages(APP_PACKAGES))
    else -> AppRule.All
}

private fun Preferences.packages(key: Preferences.Key<Set<String>>): Set<String> =
    asMap()[key].let { it as? Set<*> }.orEmpty().filterIsInstance<String>().toSet()

private fun MutablePreferences.write(rule: AppRule) = when (rule) {
    AppRule.All -> this[APP_RULE] = RULE_ALL
    is AppRule.Only -> {
        this[APP_RULE] = RULE_ONLY
        this[APP_PACKAGES] = rule.packages
    }
    is AppRule.Except -> {
        this[APP_RULE] = RULE_EXCEPT
        this[APP_PACKAGES] = rule.packages
    }
}

/** Unlike `get`, this does not throw if the file has a value of another type under this name. */
private inline fun <reified T : Any> Preferences.value(key: Preferences.Key<T>): T? = asMap()[key] as? T

private fun Preferences.countryCode(key: Preferences.Key<String>): String? =
    value(key)?.takeIf { code -> code.length == 2 && code.all { it in 'a'..'z' } }

/**
 * The test build stored only whether the TUN was used. Keep its users on the behaviour they had: a disabled VPN was
 * proxy-only, an enabled one had the proxy listeners running beside the TUN. Returns null when there is nothing to
 * migrate, so a fresh install gets [Settings.mode]'s default.
 */
private val Preferences.migrationMode: ConnectionMode?
    get() = when (value(USE_VPN)) {
        false -> ConnectionMode.PROXY
        true -> ConnectionMode.VPN_AND_PROXY
        null -> null
    }
