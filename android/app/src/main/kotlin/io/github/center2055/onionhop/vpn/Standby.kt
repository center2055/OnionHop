package io.github.center2055.onionhop.vpn

import android.app.AlarmManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.os.PowerManager
import android.os.SystemClock
import kotlinx.coroutines.cancelChildren
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.selects.select

/** Reconnecting while nobody uses the phone. Coroutines stand still while it sleeps, and so do their timeouts. */
interface Standby {
    /** Returns after about [millis], and wakes the phone for that. */
    suspend fun awaitAlarm(millis: Long)

    /** Returns when somebody turns the screen on. */
    suspend fun awaitScreenOn()

    /** Keeps the phone from falling asleep for [millis] from now on. */
    fun keepAwake(millis: Long)

    fun letSleep()
}

/** Enough for most connects. */
private const val AWAKE_MILLIS = 180_000L

/** A phone that finds no way all night must not run its battery empty. */
private const val REST_MILLIS = 300_000L

/**
 * Keeps the phone awake during [work]. Longer work stands still while the phone rests in between, and goes on after an
 * alarm or when somebody turns the screen on.
 */
suspend fun <T> Standby.stayAwake(work: suspend () -> T): T = coroutineScope {
    keepAwake(AWAKE_MILLIS)
    val renewing = launch {
        while (true) {
            awaitAlarmOrScreenOn(AWAKE_MILLIS + REST_MILLIS)
            keepAwake(AWAKE_MILLIS)
        }
    }
    try {
        work()
    } finally {
        renewing.cancel()
        letSleep()
    }
}

private suspend fun Standby.awaitAlarmOrScreenOn(millis: Long) = coroutineScope {
    val alarm = launch { awaitAlarm(millis) }
    val screenIsOn = launch { awaitScreenOn() }
    select {
        alarm.onJoin {}
        screenIsOn.onJoin {}
    }
    coroutineContext.cancelChildren()
}

class AndroidStandby(private val context: Context) : Standby {
    private val alarms = context.getSystemService(AlarmManager::class.java)
    private val wakeLock = context.getSystemService(PowerManager::class.java)
        .newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "OnionHop:connecting")
        .apply { setReferenceCounted(false) }

    override suspend fun awaitAlarm(millis: Long) {
        val alarm = PendingIntent.getBroadcast(
            context, 0, Intent(ACTION_ALARM).setPackage(context.packageName), PendingIntent.FLAG_IMMUTABLE,
        )
        alarms.setAndAllowWhileIdle(
            AlarmManager.ELAPSED_REALTIME_WAKEUP, SystemClock.elapsedRealtime() + millis, alarm,
        )
        try {
            // Android itself keeps the phone awake only until the receiver returns.
            context.broadcasts(IntentFilter(ACTION_ALARM)) { wakeLock.acquire(HANDOVER_MILLIS) }.first()
        } finally {
            alarms.cancel(alarm)
        }
    }

    override suspend fun awaitScreenOn() {
        context.broadcasts(IntentFilter(Intent.ACTION_SCREEN_ON)).first()
    }

    override fun keepAwake(millis: Long) = wakeLock.acquire(millis)

    override fun letSleep() = wakeLock.release()

    private companion object {
        const val ACTION_ALARM = "io.github.center2055.onionhop.NEXT_TRY"
        const val HANDOVER_MILLIS = 10_000L
    }
}
