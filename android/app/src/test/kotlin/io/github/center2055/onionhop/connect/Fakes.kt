package io.github.center2055.onionhop.connect

import io.github.center2055.onionhop.core.Attempt
import io.github.center2055.onionhop.core.Bootstrap
import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.core.bridge.FrontCheck
import io.github.center2055.onionhop.core.smart.CountrySignals
import io.github.center2055.onionhop.core.smart.NetworkMemory
import io.github.center2055.onionhop.core.smart.NetworkMemoryStore
import io.github.center2055.onionhop.core.tor.TorEvent
import io.github.center2055.onionhop.engine.RouteHop
import io.github.center2055.onionhop.engine.TorEngine
import io.github.center2055.onionhop.engine.TorSession
import io.github.center2055.onionhop.engine.TorStartException
import io.github.center2055.onionhop.net.WebRoute
import io.github.center2055.onionhop.net.WebText
import java.io.IOException
import kotlin.time.Duration
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import okhttp3.Request
import okio.Buffer

/** Tor gets through with the bridges and transports in [works] and is stuck at 5 % with all others. */
class FakeTorEngine(var works: (Attempt) -> Boolean = { true }) : TorEngine {
    val attempts = mutableListOf<Attempt>()
    val ports = mutableListOf<Int>()
    val sessions = mutableListOf<FakeTorSession>()
    val transports: List<Transport> get() = attempts.map { it.transport }
    var onStart: (socksPort: Int) -> Unit = {}
    var startMillis = 0L
    var runsHere = true
    var exitsAtOnce = false
    var hasRoute = true
    var exitCountries = setOf("se")

    override suspend fun checkBinary(): String =
        if (runsHere) "Tor version 0.4" else throw TorStartException.WrongBinary("exit code 126")

    override suspend fun start(
        attempt: Attempt,
        socksPort: Int,
        exitCountry: String?,
        networkEnabled: Boolean,
        proxyEnabled: Boolean,
        proxyAllowLan: Boolean,
        proxySocksPort: Int,
        proxyHttpPort: Int,
    ): TorSession {
        check(sessions.all { it.stopped }) { "two at once" }
        ports += socksPort
        onStart(socksPort)
        attempts += attempt
        delay(startMillis)
        val percent = when {
            exitCountry != null && exitCountry !in exitCountries -> 50
            works(attempt) -> 100
            else -> 5
        }
        return FakeTorSession(percent).also {
            if (!hasRoute) it.bootstrap.value = Bootstrap(0, tag = "starting", reason = "NOROUTE")
            sessions += it
            if (exitsAtOnce) it.die()
        }
    }

    override suspend fun hasExitIn(country: String): Boolean = country in exitCountries
}

class FakeTorSession(percent: Int = 100) : TorSession {
    private val exit = CompletableDeferred<Int>()
    val stopped: Boolean get() = exit.isCompleted

    override val bootstrap = MutableStateFlow(Bootstrap(percent, tag = "conn"))
    override val events = MutableSharedFlow<TorEvent>()

    fun die() = exit.complete(1)

    override suspend fun awaitExit(): Int = exit.await()
    override suspend fun setExitCountry(country: String?) = Unit
    override suspend fun newIdentity(): Duration = Duration.ZERO
    override suspend fun route(): List<RouteHop> = emptyList()
    override suspend fun circuitsTo(server: String): Set<String> = throw IOException("Tor has ended")
    override suspend fun routeFrom(exit: String, circuits: Set<String>): List<RouteHop> =
        throw IOException("Tor has ended")

    override suspend fun countryOf(ip: String): String? = throw IOException("Tor has ended")
    override suspend fun setNetworkEnabled(enabled: Boolean) = Unit
    override suspend fun stop() {
        exit.complete(0)
    }
}

/** Only what is in [alive] answers. */
class FakeServers(private val alive: Set<BridgeLine> = emptySet(), private val aliveFronts: Set<String> = emptySet()) :
    ServerCheck {
    val asked = mutableListOf<String>()
    var frontsHaveWrongDate = false

    override suspend fun connects(host: String, port: Int): Long? = answer(host, alive.any { it.host == host })

    override suspend fun acceptsWebtunnel(line: BridgeLine): Long? = answer(line.host, line in alive)

    override suspend fun forwards(check: FrontCheck, onWrongDate: () -> Unit): Boolean {
        if (frontsHaveWrongDate) onWrongDate()
        return answer(check.front, check.front in aliveFronts && !frontsHaveWrongDate) != null
    }

    override suspend fun hasTls(host: String): Boolean = answer(host, isAlive = false) != null

    private fun answer(host: String, isAlive: Boolean): Long? {
        asked += host
        return if (isAlive) 100 else null
    }
}

class FakePhone(var country: String?) : Phone {
    var network = "wifi"

    override fun countrySignals(setting: String?, remembered: String?) =
        CountrySignals(setting = setting, network = country, remembered = remembered)

    override fun networkKey(country: String?) = "$country/$network"
}

class FakeNetworkMemory : NetworkMemoryStore {
    var memory = NetworkMemory()

    override suspend fun read() = memory
    override suspend fun update(change: (NetworkMemory) -> NetworkMemory) {
        memory = change(memory)
    }
}

/** Answers with the texts in [answers] and fails for every other address. */
class FakeWeb(private val answers: Map<String, String>, private val date: String? = null) : WebRoute {
    val asked = mutableListOf<String>()
    val bodies = mutableListOf<String>()

    override suspend fun fetch(request: Request, maxBytes: Long): WebText {
        val url = request.url.toString()
        asked += url
        request.body?.let { body -> bodies += Buffer().also(body::writeTo).readUtf8() }
        delay(ANSWER_MILLIS)
        return WebText(answers[url] ?: throw IOException("HTTP status 404"), date)
    }

    private companion object {
        const val ANSWER_MILLIS = 500L
    }
}
