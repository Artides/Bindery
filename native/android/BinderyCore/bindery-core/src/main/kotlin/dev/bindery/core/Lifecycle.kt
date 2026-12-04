// Bindery core — lifecycle hooks (§4.5).
//
// The host forwards new intents through BinderyLifecycle in .NET (one line per hook, through UseBinderyLifecycle in MAUI).
// They arrive as requests to the reserved service "bindery/lifecycle", so the fixed surface does not grow.

package dev.bindery.core

import android.content.ContentProvider
import android.content.ContentValues
import android.database.Cursor
import android.net.Uri
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/**
 * Optional interface for handlers that need lifecycle hooks. [onStart] runs when the module registers;
 * [openUrl] runs on the main thread.
 */
public interface BinderyLifecycleObserver {
    public fun onStart() {}

    /** The data URI of an intent forwarded by the host (`OnNewIntent`, or the launch intent). True if handled. */
    public fun openUrl(url: Uri): Boolean = false
}

internal class LifecycleDispatcher : BinderyServiceDispatcher {
    override suspend fun dispatch(call: BinderyCall): BinderyReply = when (call.method) {
        "openUrl" -> {
            val url = Uri.parse(BinderyJson.string(BinderyJson.field(call.arguments, "url", "openUrl")))
            val observers = BinderyCore.observers
            // Every observer sees the URL; the result says whether any of them handled it.
            val handled = withContext(Dispatchers.Main.immediate) { observers.map { it.openUrl(url) }.contains(true) }
            BinderyReply.Value(handled)
        }
        else -> throw BinderyError.notImplemented() // push hooks are iOS only
    }

    companion object {
        const val SERVICE_ID = "bindery/lifecycle"
    }
}

/**
 * Starts with the process, before `Application.onCreate`, to track the foreground activity from the first one.
 * Declared in the core's manifest; serves no data.
 */
public class BinderyInitProvider : ContentProvider() {
    override fun onCreate(): Boolean {
        context?.let { BinderyContext.shared.attach(it) }
        return true
    }

    override fun query(uri: Uri, projection: Array<out String>?, selection: String?, selectionArgs: Array<out String>?, sortOrder: String?): Cursor? = null
    override fun getType(uri: Uri): String? = null
    override fun insert(uri: Uri, values: ContentValues?): Uri? = null
    override fun delete(uri: Uri, selection: String?, selectionArgs: Array<out String>?): Int = 0
    override fun update(uri: Uri, values: ContentValues?, selection: String?, selectionArgs: Array<out String>?): Int = 0
}
