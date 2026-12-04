package dev.bindery.generated.contosogreeter

import android.app.Activity
import android.content.Intent
import android.os.Bundle

/** Stands in for an external activity (a payment sheet, a picker): returns the value it was given. */
class EchoResultActivity : Activity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setResult(RESULT_OK, Intent().putExtra(EXTRA_VALUE, "echo:" + intent.getStringExtra(EXTRA_VALUE)))
        finish()
    }

    companion object {
        const val EXTRA_VALUE = "value"
    }
}
