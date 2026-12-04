// Bindery core — UI context (§4.5): application context, foreground activity, activity results and permissions
// through a transparent activity of the core. No code in the host app.

package dev.bindery.core

import android.app.Activity
import android.app.Application
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Bundle
import kotlinx.coroutines.CancellableContinuation
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.withContext
import java.lang.ref.WeakReference
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.atomic.AtomicInteger
import kotlin.coroutines.resume

/** The result of an activity started with [BinderyContext.startActivityForResult]. */
public class ActivityResult(public val resultCode: Int, public val data: Intent?) {
    public val isOk: Boolean get() = resultCode == Activity.RESULT_OK
}

/** Given to every handler: the current UI context, computed by the core. */
public class BinderyContext private constructor() {
    private val lock = Any()
    private var application: Context? = null
    /** Live activities of the app, most recently resumed last (the core's own transparent activity excluded). */
    private val activities = ArrayList<WeakReference<Activity>>()
    private var callbacksRegistered = false

    /** The application context. Available once the Bindery messenger exists (or from process start). */
    public val applicationContext: Context
        get() = synchronized(lock) { application } ?: throw BinderyError("noContext", "Bindery is not initialized yet.")

    /**
     * The most recently resumed activity that is not finishing; null when the app has no activity. While an
     * activity of another component finishes, this is already the one that will come back to the front.
     */
    public val currentActivity: Activity?
        get() = synchronized(lock) {
            activities.asReversed().firstNotNullOfOrNull { ref -> ref.get()?.takeUnless { it.isFinishing || it.isDestroyed } }
        }

    /**
     * Starts [intent] from the current activity and suspends until it returns its result. Cancelling the
     * coroutine finishes the transparent activity. If the process dies while the other activity is in front,
     * the result is lost (R11).
     */
    public suspend fun startActivityForResult(intent: Intent): ActivityResult =
        launch(PendingRequest.ForResult(intent)) as ActivityResult

    /** Requests runtime permissions; the result says which ones are granted. Already granted ones skip the dialog. */
    public suspend fun requestPermissions(vararg permissions: String): Map<String, Boolean> {
        val missing = permissions.filter { !hasPermission(it) }
        if (missing.isEmpty()) return permissions.associateWith { true }
        @Suppress("UNCHECKED_CAST")
        val granted = launch(PendingRequest.Permissions(missing.toTypedArray())) as Map<String, Boolean>
        return permissions.associateWith { granted[it] ?: hasPermission(it) }
    }

    public fun hasPermission(permission: String): Boolean =
        applicationContext.checkSelfPermission(permission) == PackageManager.PERMISSION_GRANTED

    private suspend fun launch(request: PendingRequest): Any = withContext(Dispatchers.Main.immediate) {
        val activity = currentActivity ?: throw BinderyError("noActivity", "There is no foreground activity to start from.")
        suspendCancellableCoroutine { continuation ->
            val id = Requests.add(request, continuation)
            continuation.invokeOnCancellation { Requests.cancel(id) }
            val intent = Intent(activity, BinderyResultActivity::class.java).putExtra(BinderyResultActivity.EXTRA_REQUEST, id)
            activity.startActivity(intent)
            @Suppress("DEPRECATION") activity.overridePendingTransition(0, 0)
        }
    }

    // ---------------------------------------------------------------- tracking

    internal fun attach(context: Context) {
        val app = context.applicationContext
        synchronized(lock) {
            application = app
            if (callbacksRegistered) return
            callbacksRegistered = true
        }
        (app as? Application)?.registerActivityLifecycleCallbacks(Tracker())
    }

    private inner class Tracker : Application.ActivityLifecycleCallbacks {
        /** Moves [activity] to the top (or removes it); drops collected references. */
        private fun update(activity: Activity, keep: Boolean) {
            if (activity is BinderyResultActivity) return
            synchronized(lock) {
                activities.removeAll { it.get().let { a -> a == null || a === activity } }
                if (keep) activities.add(WeakReference(activity))
            }
        }

        override fun onActivityCreated(activity: Activity, savedInstanceState: Bundle?) = update(activity, true)
        override fun onActivityStarted(activity: Activity) {}
        override fun onActivityResumed(activity: Activity) = update(activity, true)
        override fun onActivityPaused(activity: Activity) {}
        override fun onActivityStopped(activity: Activity) {}
        override fun onActivitySaveInstanceState(activity: Activity, outState: Bundle) {}
        override fun onActivityDestroyed(activity: Activity) = update(activity, false)
    }

    public companion object {
        @JvmStatic public val shared: BinderyContext = BinderyContext()
    }
}

internal sealed class PendingRequest {
    class ForResult(val intent: Intent) : PendingRequest()
    class Permissions(val permissions: Array<String>) : PendingRequest()
}

/** Requests waiting for the transparent activity, by id. In memory only: lost with the process (R11). */
internal object Requests {
    private class Entry(val request: PendingRequest, val continuation: CancellableContinuation<Any>) {
        @Volatile var activity: WeakReference<Activity>? = null
    }

    private val ids = AtomicInteger()
    private val entries = ConcurrentHashMap<Int, Entry>()

    fun add(request: PendingRequest, continuation: CancellableContinuation<Any>): Int {
        val id = ids.incrementAndGet()
        entries[id] = Entry(request, continuation)
        return id
    }

    /** The request for an activity that starts; null if it no longer exists (cancelled, or a new process). */
    fun attach(id: Int, activity: Activity): PendingRequest? {
        val e = entries[id] ?: return null
        e.activity = WeakReference(activity)
        return e.request
    }

    fun complete(id: Int, value: Any) {
        entries.remove(id)?.continuation?.resume(value)
    }

    fun cancel(id: Int) {
        val activity = entries.remove(id)?.activity?.get() ?: return
        activity.runOnUiThread { activity.finish() }
    }
}
