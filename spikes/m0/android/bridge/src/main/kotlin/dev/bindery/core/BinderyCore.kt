// M0 spike — throwaway code. Fixed Android surface (D4, D5).
package dev.bindery.core

import android.content.Context
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.Executors

object BinderyCore {
    const val ABI_VERSION = 1
    private val modules = ConcurrentHashMap<String, (ByteArray) -> Unit>()
    private val inbound = Executors.newCachedThreadPool()
    @Volatile private var appContext: Context? = null

    @JvmStatic fun initialize(context: Context, abiVersion: Int) {
        require(abiVersion == ABI_VERSION) { "Bindery ABI mismatch: core=$ABI_VERSION host=$abiVersion" }
        appContext = context.applicationContext
    }

    /** Called from C#. Never blocks: routes asynchronously. Message = [nameLen][name][payload]. */
    @JvmStatic fun send(message: ByteArray) {
        inbound.execute {
            val len = message[0].toInt() and 0xFF
            val name = String(message, 1, len, Charsets.UTF_8)
            modules[name]?.invoke(message)
        }
    }

    fun register(module: String, abiVersion: Int, handler: (ByteArray) -> Unit) {
        require(abiVersion == ABI_VERSION) { "Bindery ABI mismatch for $module" }
        check(modules.putIfAbsent(module, handler) == null) { "Duplicate Bindery module $module" }
    }

    fun emit(message: ByteArray) = onMessage(message)

    /** Bound to an [UnmanagedCallersOnly] C# method with RegisterNatives. */
    @JvmStatic private external fun onMessage(message: ByteArray)
}
