package dev.bindery.generated.acmedevice

import android.app.AlertDialog
import android.content.Intent
import android.content.IntentFilter
import android.os.BatteryManager
import dev.bindery.core.BinderyContext
import dev.bindery.core.BinderyError
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.flow
import kotlinx.coroutines.suspendCancellableCoroutine
import java.time.Instant
import kotlin.coroutines.resume

class BatteryService(private val context: BinderyContext) : BatteryServiceProtocol {
    override suspend fun getState(): BatteryState = read()

    // The flow is cancelled when the .NET caller stops: delay() then throws and the loop ends.
    override fun watch(intervalMs: Int): Flow<BatteryState> = flow {
        while (true) {
            emit(read())
            delay(intervalMs.coerceAtLeast(1).toLong())
        }
    }

    override suspend fun confirm(title: String, message: String): Boolean {
        val activity = context.currentActivity
            ?: throw BinderyError("noActivity", "No foreground activity")
        return suspendCancellableCoroutine { done ->
            AlertDialog.Builder(activity).setTitle(title).setMessage(message)
                .setPositiveButton("OK") { _, _ -> done.resume(true) }
                .setNegativeButton("Annulla") { _, _ -> done.resume(false) }
                .setOnCancelListener { done.resume(false) }
                .show()
        }
    }

    private fun read(): BatteryState {
        val battery = context.applicationContext.registerReceiver(null, IntentFilter(Intent.ACTION_BATTERY_CHANGED))
        val level = battery?.getIntExtra(BatteryManager.EXTRA_LEVEL, -1) ?: -1
        val scale = battery?.getIntExtra(BatteryManager.EXTRA_SCALE, 100) ?: 100
        val status = when (battery?.getIntExtra(BatteryManager.EXTRA_STATUS, -1)) {
            BatteryManager.BATTERY_STATUS_CHARGING -> ChargeStatus.Charging
            BatteryManager.BATTERY_STATUS_DISCHARGING,
            BatteryManager.BATTERY_STATUS_NOT_CHARGING -> ChargeStatus.Discharging
            BatteryManager.BATTERY_STATUS_FULL -> ChargeStatus.Full
            else -> ChargeStatus.Unknown
        }
        return BatteryState(level = if (level < 0 || scale <= 0) -1.0 else level.toDouble() / scale, status = status, readAt = Instant.now())
    }
}
