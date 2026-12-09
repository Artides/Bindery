// Bindery core — fixed Android surface (D4, D5), router, request dispatch, event streams, cancellation and
// calls to .NET services. Do not change the three JNI members without bumping ABI_VERSION.
//
//   static int  initialize(Context context, int abiVersion)   called from C# (hand-written JNI)
//   static void send(byte[] message)                          called from C#
//   static native void onMessage(byte[] message, View view)              bound to [UnmanagedCallersOnly] with RegisterNatives

package dev.bindery.core

import android.content.Context
import android.os.Handler
import android.os.Looper
import android.view.View
import android.util.Log
import kotlinx.coroutines.CancellableContinuation
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.CoroutineStart
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch
import kotlinx.coroutines.suspendCancellableCoroutine
import org.json.JSONObject
import java.util.concurrent.ExecutionException
import java.util.concurrent.FutureTask
import java.util.concurrent.atomic.AtomicLong
import kotlin.coroutines.coroutineContext
import kotlin.coroutines.resume
import kotlin.coroutines.resumeWithException

/** A request delivered to a generated dispatcher. */
public class BinderyCall internal constructor(
    public val id: Long,
    public val service: String,
    public val method: String,
    /** The `p` object of the request: one field per parameter. */
    public val arguments: JSONObject,
)

/** What a dispatcher produces for a request. */
public sealed class BinderyReply {
    /** A method without a return value. */
    public object Empty : BinderyReply()

    /** The JSON value of the return value (`JSONObject.NULL` for a null result). */
    public class Value(public val json: Any) : BinderyReply()

    public class NativeView(public val view: View) : BinderyReply()

    /** JSON values of the elements of an event stream. */
    public class Stream(public val events: Flow<Any>) : BinderyReply()

    public companion object {
        /** Maps each element of a handler flow to its wire representation. */
        @JvmStatic public fun <T> stream(source: Flow<T>, wire: (T) -> Any): BinderyReply = Stream(source.map { wire(it) })
    }
}

/** Generated per service: decodes arguments, calls the handler, encodes the result. */
public interface BinderyServiceDispatcher {
    public suspend fun dispatch(call: BinderyCall): BinderyReply
}

/**
 * Implemented by the generated dispatcher of a service with synchronous methods.
 * The core calls it on the thread that sent the request and answers before `send` returns.
 */
public interface BinderySynchronousDispatcher {
    public fun dispatchSynchronously(call: BinderyCall): BinderyReply
}

/** Synchronous access to the main thread for `[MainThread]` synchronous methods. */
public object BinderyMainThread {
    /**
     * Runs [block] on the main thread and returns when it has finished: inline when already there,
     * otherwise through the main looper while the calling thread waits.
     */
    @JvmStatic public fun <T> sync(block: () -> T): T {
        val main = Looper.getMainLooper()
        if (main.thread === Thread.currentThread()) return block()
        val task = FutureTask(block)
        check(Handler(main).post(task)) { "the main looper is exiting" }
        try {
            return task.get()
        } catch (e: ExecutionException) {
            throw e.cause ?: e
        }
    }
}

/** Return codes of the bridge, the same as the iOS C surface. */
public object BndResult {
    public const val OK: Int = 0
    public const val ABI_MISMATCH: Int = -1
    public const val DUPLICATE_SERVICE: Int = -2
    public const val INVALID_ARGUMENT: Int = -3
}

public object BinderyCore {
    /** ABI of the bridge surface and of generated modules. */
    public const val ABI_VERSION: Int = 1

    private const val TAG = "Bindery"

    private val lock = Any()
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
    private val services = HashMap<String, BinderyServiceDispatcher>()
    private val modules = HashMap<String, Set<String>>()
    private val running = HashMap<Long, Job>()                                  // inbound requests by id
    private val pending = HashMap<Long, CancellableContinuation<Any?>>()        // outbound requests by id
    private val streaming = HashSet<Long>()
    private val nextId = AtomicLong()
    private val lifecycleObservers = ArrayList<BinderyLifecycleObserver>()
    @Volatile private var attached = false

    init {
        services[LifecycleDispatcher.SERVICE_ID] = LifecycleDispatcher()
    }

    // ---------------------------------------------------------------- fixed surface

    /** Called once from C# with the application context. Returns a [BndResult] code. */
    @JvmStatic public fun initialize(context: Context, abiVersion: Int): Int {
        if (abiVersion != ABI_VERSION) return BndResult.ABI_MISMATCH
        BinderyContext.shared.attach(context.applicationContext)
        attached = true
        return BndResult.OK
    }

    /**
     * Called from C#. Returns at once: requests run on coroutines. The exception is a `call` message, whose
     * handler runs on this thread and answers before this returns. The array belongs to the core.
     */
    @JvmStatic public fun send(message: ByteArray) {
        receive(message)
    }

    /** Bound to an `[UnmanagedCallersOnly]` C# method with RegisterNatives. */
    @JvmStatic private external fun onMessage(message: ByteArray, view: View?)

    // ---------------------------------------------------------------- registration

    /** Called by the generated `BinderyRegistration.register()` of each module. Returns a [BndResult] code. */
    @JvmStatic public fun register(module: String, abiVersion: Int, services: Map<String, BinderyServiceDispatcher>): Int {
        if (abiVersion != ABI_VERSION) return BndResult.ABI_MISMATCH
        synchronized(lock) {
            if (modules.containsKey(module)) return BndResult.OK // idempotent per module
            for (id in services.keys) {
                if (this.services.containsKey(id)) {
                    val owner = modules.entries.firstOrNull { id in it.value }?.key ?: "?"
                    Log.e(TAG, "BND9002: Service ID '$id' is registered by both '$owner' and '$module'")
                    return BndResult.DUPLICATE_SERVICE
                }
            }
            this.services.putAll(services)
            modules[module] = services.keys.toSet()
        }
        return BndResult.OK
    }

    /** Called by generated registration code for handlers that implement [BinderyLifecycleObserver]. */
    @JvmStatic public fun addLifecycleObserver(observer: BinderyLifecycleObserver) {
        synchronized(lock) { lifecycleObservers.add(observer) }
        observer.onStart()
    }

    internal val observers: List<BinderyLifecycleObserver>
        get() = synchronized(lock) { lifecycleObservers.toList() }

    // ---------------------------------------------------------------- transport

    private fun emit(message: ByteArray, view: View? = null) {
        if (!attached) return
        onMessage(message, view)
    }

    private fun receive(message: ByteArray) {
        val env = try {
            Envelope.parse(message)
        } catch (e: BinderyError) {
            Log.e(TAG, "BND9003: dropped malformed message: ${e.message}")
            return
        }
        if (env.version != EnvelopeWriter.PROTOCOL_VERSION) {
            emit(EnvelopeWriter.status("res", env.id, "protocolError",
                BinderyError.protocol("BND9001", "unsupported protocol version ${env.version}")))
            return
        }
        when (env.type) {
            EnvelopeType.REQ -> startRequest(env)
            EnvelopeType.CALL -> runInline(env)
            EnvelopeType.CANCEL -> cancelRequest(env.id)
            EnvelopeType.RES, EnvelopeType.END -> completePending(env)
            EnvelopeType.EVT, null -> Unit // .NET services do not produce streams in the MVP
        }
    }

    // ---------------------------------------------------------------- inbound requests (.NET → native)

    private fun startRequest(env: Envelope) {
        val id = env.id
        val dispatcher = synchronized(lock) { services[env.service] }
        if (dispatcher == null) {
            emit(EnvelopeWriter.status("res", id, "notImplemented"))
            return
        }
        val call = BinderyCall(id, env.service, env.method, env.payload as? JSONObject ?: JSONObject())
        // Stored under the lock before it starts: a fast request cannot remove its entry before it is stored,
        // and a cancel always finds the job.
        synchronized(lock) {
            val job = scope.launch(start = CoroutineStart.LAZY) {
                try {
                    run(call, dispatcher)
                } finally {
                    synchronized(lock) {
                        if (running[id] === coroutineContext[Job]) running.remove(id)
                        streaming.remove(id)
                    }
                }
            }
            running[id] = job
            job.start()
        }
    }

    /**
     * A synchronous request: no coroutine, no hop. The handler runs on the sender's thread and the response
     * leaves before `send` returns, so the sender never waits on another thread.
     */
    private fun runInline(env: Envelope) {
        val call = BinderyCall(env.id, env.service, env.method, env.payload as? JSONObject ?: JSONObject())
        val dispatcher = synchronized(lock) { services[env.service] } as? BinderySynchronousDispatcher
        if (dispatcher == null) {
            emit(EnvelopeWriter.status("res", call.id, "notImplemented"))
            return
        }
        try {
            when (val reply = dispatcher.dispatchSynchronously(call)) {
                is BinderyReply.Empty -> emit(EnvelopeWriter.ok(call.id, null))
                is BinderyReply.Value -> emit(EnvelopeWriter.ok(call.id, reply.json))
                else -> emit(EnvelopeWriter.status("res", call.id, "protocolError",
                    BinderyError.protocol("BND9008", "${call.service}.${call.method}: a synchronous method returns a value or nothing")))
            }
        } catch (e: Exception) {
            emit(failure(e, call))
        }
    }

    private suspend fun run(call: BinderyCall, dispatcher: BinderyServiceDispatcher) {
        try {
            when (val reply = dispatcher.dispatch(call)) {
                is BinderyReply.Empty -> emit(EnvelopeWriter.ok(call.id, null))
                is BinderyReply.Value -> emit(EnvelopeWriter.ok(call.id, reply.json))
                is BinderyReply.NativeView -> emit(EnvelopeWriter.ok(call.id, null), reply.view)
                is BinderyReply.Stream -> {
                    synchronized(lock) { streaming.add(call.id) }
                    reply.events.collect { emit(EnvelopeWriter.event(call.id, it)) }
                    coroutineContext.ensureActive()
                    emit(EnvelopeWriter.status("end", call.id, "ok"))
                }
            }
        } catch (e: Exception) {
            emit(failure(e, call))
        }
    }

    private fun failure(error: Exception, call: BinderyCall): ByteArray {
        // A stream that already started terminates with "end"; requests with "res".
        val type = if (synchronized(lock) { call.id in streaming }) "end" else "res"
        if (error is CancellationException) return EnvelopeWriter.status(type, call.id, "cancelled")
        if (error is BinderyError) {
            return when (error.kind) {
                BinderyError.Kind.NOT_IMPLEMENTED -> EnvelopeWriter.status(type, call.id, "notImplemented")
                BinderyError.Kind.PROTOCOL_ERROR -> EnvelopeWriter.status(type, call.id, "protocolError", error)
                BinderyError.Kind.SERVICE -> EnvelopeWriter.status(type, call.id, "error", error)
            }
        }
        val unhandled = BinderyError("unhandled", error.message ?: error.toString(), mapOf("type" to error.javaClass.name))
        return EnvelopeWriter.status(type, call.id, "error", unhandled)
    }

    private fun cancelRequest(id: Long) {
        val job = synchronized(lock) { running.remove(id) }
        job?.cancel()
    }

    // ---------------------------------------------------------------- outbound requests (native → .NET managed services)

    /**
     * Calls a `[ManagedService]` implemented in .NET. Used by generated clients.
     * Returns the `p` value of the response (null when absent); the generated client decodes it.
     */
    @JvmStatic public suspend fun invoke(service: String, method: String, arguments: JSONObject): Any? {
        val id = nextId.incrementAndGet()
        return suspendCancellableCoroutine { continuation ->
            synchronized(lock) { pending[id] = continuation }
            continuation.invokeOnCancellation {
                val removed = synchronized(lock) { pending.remove(id) }
                if (removed != null) emit(EnvelopeWriter.cancel(id))
            }
            emit(EnvelopeWriter.request(id, service, method, arguments))
        }
    }

    private fun completePending(env: Envelope) {
        val continuation = synchronized(lock) { pending.remove(env.id) } ?: return // late response after cancellation
        val e = env.error
        when (env.status) {
            "ok" -> continuation.resume(env.payload)
            "notImplemented" -> continuation.resumeWithException(BinderyError.notImplemented())
            "cancelled" -> continuation.cancel(CancellationException("cancelled by .NET"))
            "error" -> continuation.resumeWithException(
                BinderyError(e?.optString("code", "unhandled") ?: "unhandled", e?.optString("message", "") ?: "", details(e)))
            else -> continuation.resumeWithException(
                BinderyError.protocol(e?.optString("code", "BND9003") ?: "BND9003", e?.optString("message", "protocol error") ?: "protocol error"))
        }
    }

    private fun details(e: JSONObject?): Map<String, String> {
        val d = e?.optJSONObject("details") ?: return emptyMap()
        val m = LinkedHashMap<String, String>()
        for (k in d.keys()) m[k] = d.optString(k)
        return m
    }
}
