package io.github.center2055.onionhop.ui.bridge

import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.semantics.SemanticsActions
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.assertIsOff
import androidx.compose.ui.test.assertIsOn
import androidx.compose.ui.test.assertIsSelected
import androidx.compose.ui.test.hasScrollToIndexAction
import androidx.compose.ui.test.hasSetTextAction
import androidx.compose.ui.test.hasText
import androidx.compose.ui.test.junit4.v2.createComposeRule
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performScrollToNode
import androidx.compose.ui.test.performSemanticsAction
import androidx.compose.ui.text.AnnotatedString
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import io.github.center2055.onionhop.AppScope
import io.github.center2055.onionhop.ConnectionState
import io.github.center2055.onionhop.FailReason
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.connect.BridgeAnswer
import io.github.center2055.onionhop.connect.ScanState
import io.github.center2055.onionhop.core.Bootstrap
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.core.bridge.CheckMemory
import io.github.center2055.onionhop.engine.RouteHop
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.settings.chosenBridgeLines
import io.github.center2055.onionhop.settings.connectChoices
import io.github.center2055.onionhop.settings.ownBridgeLines
import io.github.center2055.onionhop.ui.ConnectionActions
import io.github.center2055.onionhop.ui.theme.OnionHopTheme
import io.github.center2055.onionhop.vpn.Traffic
import io.github.center2055.onionhop.vpn.TrafficReading
import org.junit.Assert.assertEquals
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith

/** Picks bridges the way people do, with a connection that only writes down what it is asked for. */
@RunWith(AndroidJUnit4::class)
class OwnBridgesContentTest {
    @get:Rule
    val rule = createComposeRule()

    private val asked = mutableListOf<String>()
    private var settings by mutableStateOf(
        Settings(firstRunDone = true, useOwnBridges = true, ownBridges = (1..3).joinToString("\n", transform = ::line)),
    )
    private var connection by mutableStateOf<ConnectionState>(ConnectionState.Off)
    private val connecting = ConnectionState.Connecting(
        Transport.OBFS4, attempt = 1, attempts = 1, Bootstrap(2, "conn_pt"), lastFailure = null, holdsTraffic = false,
    )

    private val actions = object : ConnectionActions {
        override fun connect() { asked += "connect" }
        override fun disconnect() { asked += "disconnect" }
        override fun reconnect() { asked += "reconnect to ${settings.chosenBridgeLines().joinToString { it.host }}" }
        override fun newIdentity() = Unit
        override suspend fun route() = emptyList<RouteHop>()
        override suspend fun traffic() = TrafficReading(Traffic.None, 0)
        override suspend fun likelyCountry(): String? = null
        override suspend fun askForBridges() = BridgeAnswer.Unreachable
    }

    private fun line(number: Int) =
        "obfs4 192.0.2.$number:443 0123456789ABCDEF0123456789ABCDEF01234567 cert=${"A".repeat(70)} iat-mode=0"

    private fun text(id: Int) = InstrumentationRegistry.getInstrumentation().targetContext.getString(id)

    private fun show() {
        val inUse = settings.connectChoices()
        rule.setContent {
            OnionHopTheme {
                OwnBridgesContent(
                    settings.ownBridgeLines(), ScanState(), CheckMemory(), onCheck = { _, _ -> }, onStop = {},
                    connection, lockdown = false, connection.needsReconnect(inUse, settings.connectChoices()), actions, settings,
                    onChange = { settings = it(settings) }, onOpen = {}, onBack = {},
                )
            }
        }
    }

    /** The text field has the same words in it as a row, so this looks for the row only. */
    private fun row(number: Int) = rule.onNode(hasText("192.0.2.$number:443", substring = true))

    private fun tap(number: Int) {
        rule.onNode(hasScrollToIndexAction()).performScrollToNode(hasText("192.0.2.$number:443", substring = true))
        row(number).performClick()
        rule.waitForIdle()
    }

    private fun waitForTheSwitch() {
        rule.mainClock.advanceTimeBy(SWITCH_DELAY_MILLIS + 100)
        rule.waitForIdle()
    }

    @Test
    fun aBridgeIsPickedAndConnectedOnOneScreen() {
        show()
        tap(2)
        row(2).assertIsOn()
        assertEquals(listOf("192.0.2.2"), settings.chosenBridgeLines().map { it.host })
        assertEquals("nothing runs yet", emptyList<String>(), asked)
        rule.onNodeWithText(text(R.string.home_connect)).performClick()
        rule.runOnIdle { assertEquals(listOf("connect"), asked) }
    }

    @Test
    fun severalBridgesArePicked() {
        show()
        tap(1)
        tap(3)
        row(1).assertIsOn()
        row(2).assertIsOff()
        row(3).assertIsOn()
        assertEquals(listOf("192.0.2.1", "192.0.2.3"), settings.connectChoices().ownBridges.map { it.host })
        tap(1)
        tap(3)
        rule.onNodeWithText(text(R.string.own_bridges_all)).assertIsSelected()
        assertEquals(3, settings.connectChoices().ownBridges.size)
    }

    @Test
    fun theConnectionStartsOverOnceForSeveralBridges() {
        connection = connecting
        show()
        tap(3)
        tap(1)
        waitForTheSwitch()
        rule.runOnIdle { assertEquals(listOf("reconnect to 192.0.2.1, 192.0.2.3"), asked) }
    }

    @Test
    fun aBridgeThatHangsIsLeftWithOneTap() {
        connection = connecting
        show()
        tap(3)
        waitForTheSwitch()
        rule.runOnIdle { assertEquals(listOf("reconnect to 192.0.2.3"), asked) }
    }

    @Test
    fun afterAFailureTheNextBridgeIsTriedWithOneTap() {
        connection = ConnectionState.Failed(FailReason.NOTHING_GOT_THROUGH, 2, Transport.OBFS4, 1, holdsTraffic = true)
        show()
        tap(2)
        waitForTheSwitch()
        rule.runOnIdle { assertEquals(listOf("connect"), asked) }
        rule.onNodeWithText(text(R.string.home_disconnect)).performClick()
        rule.runOnIdle { assertEquals(listOf("connect", "disconnect"), asked) }
    }

    @Test
    fun aTapWhileTheConnectionStartsIsNotLost() {
        connection = ConnectionState.Preparing(holdsTraffic = false)
        show()
        tap(2)
        waitForTheSwitch()
        rule.runOnIdle { assertEquals(listOf("reconnect to 192.0.2.2"), asked) }
        tap(3)
        tap(3)
        waitForTheSwitch()
        rule.runOnIdle { assertEquals("the choice is the old one again", 1, asked.size) }
    }

    @Test
    fun aConnectionThatWorksIsOnlyOfferedToReconnect() {
        connection = ConnectionState.Connected(0, Transport.OBFS4, exit = null, AppScope.All)
        show()
        tap(2)
        rule.runOnIdle { assertEquals(emptyList<String>(), asked) }
        rule.onNodeWithText(text(R.string.bridge_reconnect_action)).performClick()
        rule.runOnIdle { assertEquals(listOf("reconnect to 192.0.2.2"), asked) }
    }

    private fun add(line: String) {
        rule.onNode(hasScrollToIndexAction()).performScrollToNode(hasSetTextAction())
        // Without the keyboard, which opens whenever it likes.
        rule.onNode(hasSetTextAction()).performSemanticsAction(SemanticsActions.SetText) { it(AnnotatedString(line)) }
        rule.onNode(hasScrollToIndexAction()).performScrollToNode(hasText(text(R.string.own_bridges_add)))
        rule.onNodeWithText(text(R.string.own_bridges_add)).performClick()
        rule.waitForIdle()
    }

    @Test
    fun aVanillaBridgeSaysThatItDoesNotHideTor() {
        show()
        rule.onNodeWithText(text(R.string.own_bridges_use_hint)).assertIsDisplayed()
        add("192.0.2.4:9001 0123456789ABCDEF0123456789ABCDEF01234567")
        assertEquals(Transport.VANILLA, settings.ownBridgeLines().last().transport)
        val use = "${text(R.string.own_bridges_use_hint)} ${text(R.string.own_bridges_vanilla)}"
        rule.onNodeWithText(use).assertIsDisplayed()
        rule.onNode(hasScrollToIndexAction()).performScrollToNode(hasText("192.0.2.4:9001", substring = true))
        rule.onNodeWithText(text(R.string.bridge_shows_tor)).assertIsDisplayed()
    }

    @Test
    fun addingABridgeShowsTheListAgain() {
        show()
        tap(2)
        add(line(4))
        assertEquals(4, settings.ownBridgeLines().size)
        assertEquals("the new one is picked too", listOf("192.0.2.2", "192.0.2.4"), settings.chosenBridgeLines().map { it.host })
        row(2).assertIsOn()
    }
}
