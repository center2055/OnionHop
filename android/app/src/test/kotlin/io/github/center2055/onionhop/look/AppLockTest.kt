package io.github.center2055.onionhop.look

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class AppLockTest {
    private var now = 1_000L
    private val lock = AppLock { now }

    /** The lock is on and Android has asked successfully. */
    private fun open() {
        assertTrue(lock.shown(isNeeded = true))
        lock.asking()
        lock.answered(confirmed = true)
        assertTrue(lock.isOpen)
    }

    private fun comeBackAfter(millis: Long) {
        lock.left()
        now += millis
        lock.cameBack()
    }

    @Test
    fun `a new process begins closed and asks once`() {
        assertFalse(lock.isOpen)
        assertTrue(lock.shown(isNeeded = true))
        lock.asking()
        assertFalse("turning the phone meanwhile must not ask twice", lock.shown(isNeeded = true))
        lock.answered(confirmed = true)
        assertTrue(lock.isOpen)
        assertFalse(lock.shown(isNeeded = true))
    }

    @Test
    fun `whoever does not confirm stays outside and is not asked again and again`() {
        lock.shown(isNeeded = true)
        lock.asking()
        lock.left() // Android's question can cover the whole screen
        lock.cameBack()
        lock.answered(confirmed = false)
        assertFalse(lock.isOpen)
        assertFalse(lock.shown(isNeeded = true))

        comeBackAfter(0)
        assertTrue("the next visit asks by itself", lock.shown(isNeeded = true))
    }

    @Test
    fun `leaving the app closes it at once`() {
        open()
        lock.left()
        assertFalse(lock.isOpen)
        lock.cameBack()
        assertTrue(lock.shown(isNeeded = true))
    }

    @Test
    fun `a short visit to something the app has opened does not close it`() {
        open()
        lock.openedOtherApp()
        comeBackAfter(60_000)
        assertTrue(lock.isOpen)
        assertFalse(lock.shown(isNeeded = true))

        lock.openedOtherApp()
        comeBackAfter(60_001)
        assertFalse(lock.isOpen)
    }

    @Test
    fun `a dialog over the app does not excuse leaving it later`() {
        open()
        lock.openedOtherApp()
        lock.shown(isNeeded = true) // the VPN question was closed again without covering the app
        lock.left()
        assertFalse(lock.isOpen)
    }

    @Test
    fun `turning the lock on does not close the open app`() {
        assertFalse(lock.shown(isNeeded = false))
        assertTrue(lock.isOpen)
    }

    @Test
    fun `without a screen lock on the phone nobody is locked out`() {
        open()
        comeBackAfter(0)
        assertFalse(lock.shown(isNeeded = false))
        assertTrue(lock.isOpen)
    }

    @Test
    fun `a hidden app waits for a tap where the question of Android shows our name`() {
        for (look in AppLook.entries) {
            assertTrue("$look on Android 14", look.asksForLockAtOnce(sdk = 34))
            for (sdk in 35..36) assertEquals("$look with API $sdk", look == AppLook.ONIONHOP, look.asksForLockAtOnce(sdk))
        }
    }

    @Test
    fun `without a question the app stays closed until somebody confirms`() {
        assertTrue(lock.shown(isNeeded = true))
        assertFalse(lock.isOpen)
        comeBackAfter(0)
        assertTrue(lock.shown(isNeeded = true))
        assertFalse(lock.isOpen)

        lock.asking() // the tap
        lock.answered(confirmed = true)
        assertTrue(lock.isOpen)
    }
}
