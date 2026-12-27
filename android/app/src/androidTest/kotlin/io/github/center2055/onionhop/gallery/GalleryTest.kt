package io.github.center2055.onionhop.gallery

import android.graphics.Bitmap
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.graphics.asAndroidBitmap
import androidx.compose.ui.graphics.layer.GraphicsLayer
import androidx.compose.ui.graphics.rememberGraphicsLayer
import androidx.compose.ui.test.junit4.v2.createComposeRule
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import java.io.File
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith

/** Saves a picture of every important screen, for people to look at. CI only runs it on one version of Android. */
@RunWith(AndroidJUnit4::class)
class GalleryTest {
    @get:Rule
    val rule = createComposeRule()

    private val instrumentation = InstrumentationRegistry.getInstrumentation()
    private val folder = File(instrumentation.targetContext.getExternalFilesDir(null), "gallery")

    @Test
    fun savePictures() {
        folder.deleteRecursively()
        assertTrue(folder.mkdirs())
        val pictures = Frame.All.flatMap { frame -> shots.map { frame to it } } +
            Frame.Special.flatMap { frame -> shots.filter { it.isMain }.map { frame to it } } +
            Frame.Narrow.flatMap { frame -> shots.filter { it.isTight }.map { frame to it } }

        var current by mutableStateOf(pictures.first())
        lateinit var layer: GraphicsLayer
        rule.mainClock.autoAdvance = false
        rule.setContent {
            val (frame, shot) = current
            layer = rememberGraphicsLayer()
            key(frame, shot) { FixedWindow(frame, layer) { ShownScreen(shot, frame.theme) } }
        }
        for (picture in pictures) {
            val (frame, shot) = picture
            rule.runOnUiThread { current = picture }
            settle()
            shot.prepare(rule)
            settle()
            save(layer, "${frame.name}-${shot.name}", frame)
        }
        assertEquals(pictures.size, folder.list().orEmpty().size)
    }

    /** Ends the animations. Some lists are also read and sorted in the background, which takes real time. */
    private fun settle() {
        repeat(SETTLE_STEPS) {
            rule.mainClock.advanceTimeBy(SETTLE_STEP_MILLIS)
            Thread.sleep(REAL_STEP_MILLIS)
        }
        instrumentation.waitForIdleSync() // until the last frame is drawn
    }

    private fun save(layer: GraphicsLayer, name: String, frame: Frame) {
        val picture = runBlocking(Dispatchers.Main) { layer.toImageBitmap() }.asAndroidBitmap()
        assertEquals("$name has the wrong size", frame.pixels, picture.width to picture.height)
        File(folder, "$name.png").outputStream().use { file ->
            picture.copy(Bitmap.Config.ARGB_8888, false).compress(Bitmap.CompressFormat.PNG, 100, file)
        }
    }

    private companion object {
        const val SETTLE_STEPS = 6
        const val SETTLE_STEP_MILLIS = 400L
        const val REAL_STEP_MILLIS = 40L
    }
}
