package io.github.center2055.onionhop.selftest

import android.app.Activity
import android.content.Intent
import android.net.VpnService
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.selection.SelectionContainer
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import java.util.concurrent.TimeUnit
import kotlin.concurrent.thread

/** First test build only: shows whether this device can run OnionHop's parts. */
class SelfTestActivity : ComponentActivity() {
    private val results = mutableStateListOf<SelfTest.Result>()
    private val consent = registerForActivityResult(ActivityResultContracts.StartActivityForResult()) {
        if (it.resultCode == Activity.RESULT_OK) testVpn()
        else results += SelfTest.Result("Open the VPN", false, "not allowed")
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        val test = SelfTest(this)
        thread { test.all().forEach { r -> runOnUiThread { results += r } } }
        setContent {
            MaterialTheme {
                Surface(Modifier.fillMaxSize()) {
                    SelectionContainer {
                        Column(
                            Modifier.safeDrawingPadding().verticalScroll(rememberScrollState()).padding(24.dp),
                            verticalArrangement = Arrangement.spacedBy(12.dp),
                        ) {
                            Text("OnionHop self-test", style = MaterialTheme.typography.headlineSmall)
                            Text(test.device)
                            results.forEach {
                                Text("${if (it.ok) "OK" else "FAILED"}  ${it.name}", style = MaterialTheme.typography.titleMedium)
                                Text(it.detail, style = MaterialTheme.typography.bodySmall)
                            }
                            Button(onClick = {
                                val ask = VpnService.prepare(this@SelfTestActivity)
                                if (ask == null) testVpn() else consent.launch(ask)
                            }) { Text("Test the VPN") }
                        }
                    }
                }
            }
        }
    }

    private fun testVpn() {
        startService(Intent(this, SelfTestVpnService::class.java))
        thread {
            val r = SelfTestVpnService.results.poll(10, TimeUnit.SECONDS)
                ?: SelfTest.Result("Open the VPN", false, "no answer")
            runOnUiThread { results += r }
        }
    }
}
