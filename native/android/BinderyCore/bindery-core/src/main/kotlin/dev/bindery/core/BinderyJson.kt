// Bindery core — value codecs shared by generated code (§5.4, D16). The wire format is identical in C#,
// Swift and Kotlin. Values are org.json values: JSONObject, JSONArray, String, Number, Boolean, JSONObject.NULL.

package dev.bindery.core

import org.json.JSONArray
import org.json.JSONObject
import java.math.BigDecimal
import java.time.Instant
import java.time.LocalDateTime
import java.time.OffsetDateTime
import java.time.ZoneOffset
import java.time.format.DateTimeFormatter
import java.time.format.DateTimeParseException
import java.time.temporal.ChronoUnit
import java.util.Base64
import java.util.UUID

public object BinderyJson {
    private val instantFormat: DateTimeFormatter =
        DateTimeFormatter.ofPattern("yyyy-MM-dd'T'HH:mm:ss.SSS'Z'").withZone(ZoneOffset.UTC)
    private val offsetFormat: DateTimeFormatter = DateTimeFormatter.ofPattern("yyyy-MM-dd'T'HH:mm:ss.SSSxxx")

    // ---------------------------------------------------------------- objects

    /** A required field: missing or null is a codec error. */
    @JvmStatic public fun field(o: JSONObject, key: String, type: String): Any {
        val v = o.opt(key)
        if (v == null || v == JSONObject.NULL) throw BinderyError.codec("$type: missing required property '$key'")
        return v
    }

    /** An optional field: missing and null both read as null. */
    @JvmStatic public fun optField(o: JSONObject, key: String): Any? {
        val v = o.opt(key)
        return if (v == null || v == JSONObject.NULL) null else v
    }

    @JvmStatic public fun obj(v: Any?, type: String): JSONObject =
        v as? JSONObject ?: throw BinderyError.codec("$type: expected an object, found ${describe(v)}")

    @JvmStatic public fun isNull(v: Any?): Boolean = v == null || v == JSONObject.NULL

    /** Reads a nullable value. */
    @JvmStatic public inline fun <T> nullable(v: Any?, read: (Any) -> T): T? = if (isNull(v)) null else read(v!!)

    /** Writes a nullable value. */
    @JvmStatic public inline fun <T : Any> writeNullable(v: T?, write: (T) -> Any): Any = if (v == null) JSONObject.NULL else write(v)

    // ---------------------------------------------------------------- scalars

    @JvmStatic public fun bool(v: Any?): Boolean = v as? Boolean ?: throw BinderyError.codec("expected a boolean, found ${describe(v)}")

    @JvmStatic public fun string(v: Any?): String = v as? String ?: throw BinderyError.codec("expected a string, found ${describe(v)}")

    @JvmStatic public fun int(v: Any?): Int {
        val l = integral(v, "a 32-bit integer")
        if (l < Int.MIN_VALUE || l > Int.MAX_VALUE) throw BinderyError.codec("$l does not fit a 32-bit integer")
        return l.toInt()
    }

    @JvmStatic public fun long(v: Any?): Long = integral(v, "a 64-bit integer")

    private fun integral(v: Any?, what: String): Long = when (v) {
        is Int -> v.toLong()
        is Long -> v
        is Short -> v.toLong()
        is Byte -> v.toLong()
        is BigDecimal -> try { v.longValueExact() } catch (e: ArithmeticException) { throw BinderyError.codec("$v is not $what") }
        is java.math.BigInteger -> try { v.longValueExact() } catch (e: ArithmeticException) { throw BinderyError.codec("$v is not $what") }
        else -> throw BinderyError.codec("expected $what, found ${describe(v)}")
    }

    @JvmStatic public fun double(v: Any?): Double = (v as? Number)?.toDouble() ?: throw BinderyError.codec("expected a number, found ${describe(v)}")

    @JvmStatic public fun float(v: Any?): Float = (v as? Number)?.toFloat() ?: throw BinderyError.codec("expected a number, found ${describe(v)}")

    /** NaN and infinities have no JSON representation. */
    @JvmStatic public fun writeDouble(v: Double): Any {
        if (!v.isFinite()) throw BinderyError.codec("$v cannot be represented in JSON")
        return v
    }

    @JvmStatic public fun writeFloat(v: Float): Any {
        if (!v.isFinite()) throw BinderyError.codec("$v cannot be represented in JSON")
        return v
    }

    /** `decimal`: invariant-culture string. */
    @JvmStatic public fun decimal(v: Any?): BigDecimal {
        val s = v as? String ?: throw BinderyError.codec("decimal must be a string, found ${describe(v)}")
        return try { BigDecimal(s) } catch (e: NumberFormatException) { throw BinderyError.codec("'$s' is not a valid decimal") }
    }

    @JvmStatic public fun writeDecimal(v: BigDecimal): Any = v.toPlainString()

    /** `DateTime`: RFC 3339 in UTC with `Z`, millisecond precision; a value without offset is UTC. */
    @JvmStatic public fun instant(v: Any?): Instant {
        val s = v as? String ?: throw BinderyError.codec("date must be a string, found ${describe(v)}")
        return try {
            OffsetDateTime.parse(s, DateTimeFormatter.ISO_OFFSET_DATE_TIME).toInstant()
        } catch (e: DateTimeParseException) {
            try { LocalDateTime.parse(s, DateTimeFormatter.ISO_LOCAL_DATE_TIME).toInstant(ZoneOffset.UTC) } catch (e2: DateTimeParseException) {
                throw BinderyError.codec("'$s' is not an RFC 3339 date")
            }
        }
    }

    @JvmStatic public fun writeInstant(v: Instant): Any = instantFormat.format(v.truncatedTo(ChronoUnit.MILLIS))

    /** `DateTimeOffset`: RFC 3339 with offset. */
    @JvmStatic public fun offsetDateTime(v: Any?): OffsetDateTime {
        val s = v as? String ?: throw BinderyError.codec("date must be a string, found ${describe(v)}")
        return try {
            OffsetDateTime.parse(s, DateTimeFormatter.ISO_OFFSET_DATE_TIME)
        } catch (e: DateTimeParseException) {
            try { LocalDateTime.parse(s, DateTimeFormatter.ISO_LOCAL_DATE_TIME).atOffset(ZoneOffset.UTC) } catch (e2: DateTimeParseException) {
                throw BinderyError.codec("'$s' is not an RFC 3339 date")
            }
        }
    }

    @JvmStatic public fun writeOffsetDateTime(v: OffsetDateTime): Any = offsetFormat.format(v)

    /** `Guid`: 36 lower-case characters. */
    @JvmStatic public fun uuid(v: Any?): UUID {
        val s = v as? String ?: throw BinderyError.codec("GUID must be a string, found ${describe(v)}")
        if (s.length != 36) throw BinderyError.codec("'$s' is not a GUID")
        return try { UUID.fromString(s) } catch (e: IllegalArgumentException) { throw BinderyError.codec("'$s' is not a GUID") }
    }

    @JvmStatic public fun writeUuid(v: UUID): Any = v.toString()

    /** `byte[]`: standard Base64. */
    @JvmStatic public fun bytes(v: Any?): ByteArray {
        val s = v as? String ?: throw BinderyError.codec("bytes must be a Base64 string, found ${describe(v)}")
        return try { Base64.getDecoder().decode(s) } catch (e: IllegalArgumentException) { throw BinderyError.codec("invalid Base64") }
    }

    @JvmStatic public fun writeBytes(v: ByteArray): Any = Base64.getEncoder().encodeToString(v)

    // ---------------------------------------------------------------- collections

    @JvmStatic public inline fun <T> list(v: Any?, item: (Any?) -> T): List<T> {
        val a = v as? JSONArray ?: throw BinderyError.codec("expected an array, found ${describe(v)}")
        return List(a.length()) { item(a.opt(it)) }
    }

    @JvmStatic public inline fun <T> writeList(v: List<T>, item: (T) -> Any): JSONArray {
        val a = JSONArray()
        for (x in v) a.put(item(x))
        return a
    }

    @JvmStatic public inline fun <T> map(v: Any?, item: (Any?) -> T): Map<String, T> {
        val o = v as? JSONObject ?: throw BinderyError.codec("expected an object, found ${describe(v)}")
        val m = LinkedHashMap<String, T>(o.length())
        for (k in o.keys()) m[k] = item(o.opt(k))
        return m
    }

    @JvmStatic public inline fun <T> writeMap(v: Map<String, T>, item: (T) -> Any): JSONObject {
        val o = JSONObject()
        for ((k, x) in v) o.put(k, item(x))
        return o
    }

    @JvmStatic public fun describe(v: Any?): String = when (v) {
        null -> "nothing"
        JSONObject.NULL -> "null"
        is JSONObject -> "an object"
        is JSONArray -> "an array"
        is String -> "a string"
        is Boolean -> "a boolean"
        is Number -> "the number $v"
        else -> v.javaClass.simpleName
    }
}
