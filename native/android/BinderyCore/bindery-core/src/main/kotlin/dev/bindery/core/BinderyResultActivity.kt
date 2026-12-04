// Bindery core — transparent activity that starts an intent for a result or requests permissions (§4.5).

package dev.bindery.core

import android.app.Activity
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Bundle
import android.util.Log

public class BinderyResultActivity : Activity() {
    private var requestId = 0
    private var completed = false

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        requestId = intent.getIntExtra(EXTRA_REQUEST, 0)
        val request = Requests.attach(requestId, this)
        if (request == null) {
            // Cancelled meanwhile, or the process was recreated while the other activity was in front (R11).
            Log.w("Bindery", "BND9007: the result of an external activity was lost (request $requestId no longer exists)")
            finishQuietly()
            return
        }
        if (savedInstanceState != null) return // recreated: the pending result or dialog is still on its way
        when (request) {
            is PendingRequest.ForResult -> try {
                @Suppress("DEPRECATION") startActivityForResult(request.intent, REQUEST_CODE)
            } catch (e: Exception) {
                Log.e("Bindery", "could not start ${request.intent}: $e")
                complete(ActivityResult(RESULT_CANCELED, null))
            }
            is PendingRequest.Permissions -> requestPermissions(request.permissions, REQUEST_CODE)
        }
    }

    @Deprecated("Deprecated in Java")
    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        @Suppress("DEPRECATION") super.onActivityResult(requestCode, resultCode, data)
        if (requestCode == REQUEST_CODE) complete(ActivityResult(resultCode, data))
    }

    override fun onRequestPermissionsResult(requestCode: Int, permissions: Array<out String>, grantResults: IntArray) {
        super.onRequestPermissionsResult(requestCode, permissions, grantResults)
        if (requestCode != REQUEST_CODE) return
        val result = LinkedHashMap<String, Boolean>()
        permissions.forEachIndexed { i, p -> result[p] = grantResults.getOrNull(i) == PackageManager.PERMISSION_GRANTED }
        complete(result)
    }

    private fun complete(value: Any) {
        if (completed) return
        completed = true
        Requests.complete(requestId, value)
        finishQuietly()
    }

    private fun finishQuietly() {
        finish()
        @Suppress("DEPRECATION") overridePendingTransition(0, 0)
    }

    internal companion object {
        const val EXTRA_REQUEST = "dev.bindery.core.request"
        private const val REQUEST_CODE = 0x6264 // "bd"
    }
}
