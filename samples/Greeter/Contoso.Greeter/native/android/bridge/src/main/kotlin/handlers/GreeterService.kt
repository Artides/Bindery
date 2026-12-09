package dev.bindery.generated.contosogreeter

import android.app.AlertDialog
import android.content.Intent
import android.net.Uri
import android.os.Looper
import com.contoso.analytics.Analytics
import com.contoso.crypto.Crypto
import dev.bindery.core.BinderyContext
import dev.bindery.core.BinderyError
import dev.bindery.core.BinderyLifecycleObserver
import io.noties.markwon.Markwon
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.flow
import kotlinx.coroutines.suspendCancellableCoroutine
import java.time.Instant
import java.util.concurrent.atomic.AtomicInteger
import kotlin.coroutines.resume

/**
 * Native implementation of `Contoso.Greeter.IGreeterService` (`contoso.greeter/greeter`).
 * This file is yours: Bindery created it once and will never change it.
 */
class GreeterService(private val context: BinderyContext) : GreeterServiceProtocol, BinderyLifecycleObserver {
    private val handlersCancelled = AtomicInteger()
    private val streamsStopped = AtomicInteger()
    @Volatile private var lastUrl: String? = null

    private class PanelLabel(activity: android.app.Activity) : android.widget.TextView(activity)

    override suspend fun createPanel(): android.view.View {
        check(Looper.myLooper() == Looper.getMainLooper())
        val activity = context.currentActivity ?: throw BinderyError("noActivity", "No foreground activity")
        return PanelLabel(activity).apply {
            text = "Created in Kotlin"
            gravity = android.view.Gravity.CENTER
        }
    }

    // ---- request/response

    override suspend fun greet(request: GreetingRequest): Greeting {
        val salutation = when (request.mood) {
            Mood.Neutral -> "Hello"
            Mood.Happy -> "Hi there"
            Mood.Grumpy -> "Oh, it's you"
        }
        val suffix = request.locale?.let { " ($it)" } ?: ""
        val text = "$salutation, ${request.name}!$suffix"
        return Greeting(text = text, createdAt = Instant.now(), length = text.length)
    }

    override suspend fun add(a: Int, b: Int): Int {
        val sum = a.toLong() + b
        if (sum < Int.MIN_VALUE || sum > Int.MAX_VALUE)
            throw BinderyError("overflow", "$a + $b overflows Int32", mapOf("a" to "$a", "b" to "$b"))
        return sum.toInt()
    }

    override suspend fun fail(code: String, message: String) {
        throw BinderyError(code, message, mapOf("source" to "kotlin"))
    }

    // Deliberately left as the scaffold: it exercises the notImplemented status.
    override suspend fun notImplementedYet(): String = throw BinderyError.notImplemented()

    override suspend fun echo(value: AllTypes): AllTypes = value

    // ---- events

    override fun count(count: Int): Flow<Int> = flow { for (i in 0 until count) emit(i) }

    override fun failingCount(failAfter: Int): Flow<Int> = flow {
        for (i in 0 until failAfter) emit(i)
        throw BinderyError("streamFailed", "failed after $failAfter items")
    }

    override fun tick(intervalMs: Int): Flow<Int> = flow {
        var i = 0
        try {
            while (true) {
                emit(i++)
                delay(intervalMs.toLong())
            }
        } catch (e: CancellationException) {
            streamsStopped.incrementAndGet()
            throw e
        }
    }

    // ---- cancellation

    override suspend fun waitForCancellation() {
        try {
            delay(60_000)
        } catch (e: CancellationException) {
            handlersCancelled.incrementAndGet()
            throw e
        }
    }

    override suspend fun cancellationReport(): CancellationReport =
        CancellationReport(handlersCancelled = handlersCancelled.get(), streamsStopped = streamsStopped.get())

    // ---- reverse services

    override suspend fun greetCurrentUser(): String = "Hello, ${GreeterHostClient.getUserName()}!"

    // A typed error thrown by the .NET host arrives here as BinderyError and goes back unchanged.
    override suspend fun checkedDouble(value: Int): Int = GreeterHostClient.validate(value) * 2

    // ---- threading and UI context

    override fun addNow(a: Int, b: Int): Int = a + b

    override fun failNow(code: String, message: String) {
        throw BinderyError(code, message, mapOf("source" to "kotlin"))
    }

    override fun isOnMainThreadNow(): Boolean = Looper.myLooper() == Looper.getMainLooper()

    override fun isOnMainThreadSynchronized(): Boolean = Looper.myLooper() == Looper.getMainLooper()

    override suspend fun isOnMainThread(): Boolean = Looper.myLooper() == Looper.getMainLooper()

    override suspend fun isOnMainThreadUnannotated(): Boolean = Looper.myLooper() == Looper.getMainLooper()

    /** Shows a dialog titled [title] over the foreground activity, then dismisses it. */
    override suspend fun presentAndDismiss(title: String): String {
        val activity = context.currentActivity ?: throw BinderyError("noActivity", "there is no foreground activity")
        val dialog = AlertDialog.Builder(activity).setTitle(title).setMessage("Bindery").create()
        suspendCancellableCoroutine { c ->
            dialog.setOnShowListener { c.resume(Unit) }
            dialog.show()
        }
        if (!dialog.isShowing) throw BinderyError("notPresented", "the dialog is not showing")
        dialog.dismiss()
        return title
    }

    override suspend fun activityResult(value: String): String {
        val intent = Intent(context.applicationContext, EchoResultActivity::class.java).putExtra(EchoResultActivity.EXTRA_VALUE, value)
        val result = context.startActivityForResult(intent)
        if (!result.isOk) throw BinderyError("cancelled", "the activity returned ${result.resultCode}")
        return result.data?.getStringExtra(EchoResultActivity.EXTRA_VALUE) ?: throw BinderyError("noData", "the activity returned no value")
    }

    override suspend fun requestPermissions(permissions: List<String>): Map<String, Boolean> =
        context.requestPermissions(*permissions.toTypedArray())

    // ---- lifecycle

    override fun openUrl(url: Uri): Boolean {
        if (url.scheme != "greeter") return false
        lastUrl = url.toString()
        return true
    }

    override suspend fun lastOpenedUrl(): String? = lastUrl

    // ---- native dependencies (M4): a local AAR, a local JAR and a Maven artifact with AndroidX dependencies

    override suspend fun track(eventName: String): Int = Analytics.shared().track(eventName)

    override suspend fun checksum(data: ByteArray): Long = Crypto.checksum(data)

    override suspend fun hypotenuse(a: Double, b: Double): Double = Math.hypot(a, b)

    override suspend fun vendorVersions(): VendorVersions = VendorVersions(analytics = Analytics.VERSION, crypto = Crypto.VERSION)

    override suspend fun renderMarkdown(markdown: String): String =
        Markwon.create(context.applicationContext).toMarkdown(markdown).toString()
}
