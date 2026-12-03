// M0 spike — throwaway code. Echo module: [header][mode][...]; mode 0 → background, 1 → main looper.
package dev.bindery.core

import android.os.Handler
import android.os.Looper
import java.util.concurrent.Executors

object SpikeModule {
    private val bg = Executors.newFixedThreadPool(4)
    private val main = Handler(Looper.getMainLooper())

    @JvmStatic fun register() {
        BinderyCore.register("spike", BinderyCore.ABI_VERSION) { msg ->
            val headerLen = 1 + (msg[0].toInt() and 0xFF)
            val mode = if (msg.size > headerLen) msg[headerLen].toInt() else 0
            if (mode == 1) main.post { BinderyCore.emit(msg) } else bg.execute { BinderyCore.emit(msg) }
        }
    }
}
