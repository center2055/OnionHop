package io.github.center2055.onionhop

import android.app.Activity
import android.content.Intent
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
import androidx.compose.material3.Button
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import io.github.center2055.onionhop.selftest.SelfTestActivity

/** Test build: a plain screen to try the connection before the real interface exists. */
class MainActivity : ComponentActivity() {
    private val app get() = application as OnionHopApp
    private val consent = registerForActivityResult(ActivityResultContracts.StartActivityForResult()) {
        app.vpn.onPermissionResult(it.resultCode == Activity.RESULT_OK)
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        setContent {
            val state by app.connection.state.collectAsStateWithLifecycle()
            MaterialTheme {
                Surface(Modifier.fillMaxSize()) {
                    Column(
                        Modifier.safeDrawingPadding().padding(24.dp),
                        verticalArrangement = Arrangement.spacedBy(16.dp, Alignment.CenterVertically),
                        horizontalAlignment = Alignment.CenterHorizontally,
                    ) {
                        Text("OnionHop test build", style = MaterialTheme.typography.headlineSmall)
                        Text(state.toString())
                        if (state is ConnectionState.Off || state is ConnectionState.Failed) {
                            Button(onClick = { app.vpn.connect()?.let(consent::launch) }) { Text("Connect") }
                        } else {
                            Button(onClick = app.connection::disconnect) { Text("Disconnect") }
                        }
                        TextButton(onClick = { startActivity(Intent(this@MainActivity, SelfTestActivity::class.java)) }) {
                            Text("Self-test")
                        }
                    }
                }
            }
        }
    }
}
