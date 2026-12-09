// Bindery core — message envelope (§5.1). JSON UTF-8:
//   {"v":1,"t":"req","id":42,"svc":"contoso.payments/payment","m":"pay","p":{...}}

package dev.bindery.core

import org.json.JSONException
import org.json.JSONObject

internal enum class EnvelopeType(val wire: String) {
    REQ("req"), CALL("call"), RES("res"), CANCEL("cancel"), EVT("evt"), END("end");

    companion object {
        fun parse(s: String?): EnvelopeType? = values().firstOrNull { it.wire == s }
    }
}

internal class Envelope private constructor(private val json: JSONObject) {
    val version: Int = json.optInt("v", -1)
    val type: EnvelopeType? = EnvelopeType.parse(json.optString("t", ""))
    val id: Long = json.optLong("id", 0)
    val service: String = json.optString("svc", "")
    val method: String = json.optString("m", "")
    val status: String? = if (json.isNull("s")) null else json.optString("s")
    val error: JSONObject? = json.optJSONObject("e")

    /** The `p` value: null when absent, `JSONObject.NULL` when null. */
    val payload: Any? = json.opt("p")

    companion object {
        fun parse(message: ByteArray): Envelope {
            val json = try {
                JSONObject(String(message, Charsets.UTF_8))
            } catch (e: JSONException) {
                throw BinderyError.protocol("BND9003", "malformed message: ${e.message}")
            }
            return Envelope(json)
        }
    }
}

internal object EnvelopeWriter {
    const val PROTOCOL_VERSION = 1

    private fun header(type: String, id: Long): JSONObject =
        JSONObject().put("v", PROTOCOL_VERSION).put("t", type).put("id", id)

    private fun bytes(o: JSONObject): ByteArray = o.toString().toByteArray(Charsets.UTF_8)

    fun request(id: Long, service: String, method: String, payload: JSONObject): ByteArray =
        bytes(header("req", id).put("svc", service).put("m", method).put("p", payload))

    /** [payload] null means no `p` (methods without a return value); `JSONObject.NULL` is a null result. */
    fun ok(id: Long, payload: Any?): ByteArray {
        val o = header("res", id).put("s", "ok")
        if (payload != null) o.put("p", payload)
        return bytes(o)
    }

    fun status(type: String, id: Long, status: String, error: BinderyError? = null): ByteArray {
        val o = header(type, id).put("s", status)
        if (error != null) {
            val details = JSONObject()
            for ((k, v) in error.details) details.put(k, v)
            o.put("e", JSONObject().put("code", error.code).put("message", error.message).put("details", details))
        }
        return bytes(o)
    }

    fun event(id: Long, payload: Any): ByteArray = bytes(header("evt", id).put("p", payload))

    fun cancel(id: Long): ByteArray = bytes(header("cancel", id))
}
