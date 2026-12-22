package io.github.center2055.onionhop.vpn

import android.app.AlarmManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.os.PowerManager
import android.os.SystemClock
import kotlinx.coroutines.flow.first

/** Reconnecting while nobody uses the phone. Coroutines stand still while it sleeps, and so do their timeouts. */
interface Standby {
    /** Returns after about [millis], and wakes the phone for that. */
    suspend fun awaitAlarm(millis: Long)

    /** Returns when somebody turns the screen on. */
    suspend fun awaitScreenOn()

    /** Keeps the phone from falling asleep during [work], within reason. */
    suspend fun <T> stayAwake(work: suspend () -> T): T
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

    override suspend fun <T> stayAwake(work: suspend () -> T): T {
        wakeLock.acquire(AWAKE_LIMIT_MILLIS)
        return try {
            work()
        } finally {
            wakeLock.release()
        }
    }

    private companion object {
        const val ACTION_ALARM = "io.github.center2055.onionhop.NEXT_TRY"
        const val HANDOVER_MILLIS = 10_000L

        /** Enough for most connects. A phone that finds no way all night must not run its battery empty. */
        const val AWAKE_LIMIT_MILLIS = 180_000L
    }
}
