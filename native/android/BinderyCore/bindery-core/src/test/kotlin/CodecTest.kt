// Kotlin side of the wire format (§5.4): one check per row of the type table, plus a full DTO written the way
// the C# codec writes it. Runs on the JVM (./gradlew :bindery-core:testDebugUnitTest), against the generated
// models of the Engine golden files (tests/Bindery.Engine.Tests/Golden/kotlin), in their package; the file sits
// outside dev/bindery/generated because the repository ignores **/native/**/generated/. On the JVM org.json is the
// reference implementation, not Android's: the device self-tests cover the latter.

package dev.bindery.generated.contosogolden

import dev.bindery.core.BinderyError
import dev.bindery.core.BinderyJson
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test
import java.math.BigDecimal
import java.time.Instant
import java.util.UUID

class CodecTest {
    /** Parses a single JSON value. */
    private fun parse(text: String): Any? = JSONObject("{\"v\":$text}").opt("v")

    /** Writes a single JSON value. */
    private fun json(value: Any?): String = JSONObject().put("v", value).toString().removePrefix("{\"v\":").removeSuffix("}")

    private fun codecError(body: () -> Unit) {
        val e = assertThrows(BinderyError::class.java) { body() }
        assertEquals("BND9004", e.code)
    }

    private fun keys(o: JSONObject): Set<String> = o.keys().asSequence().toSet()

    /** JSON documents compared as values (key order and number spelling aside). */
    private fun same(a: Any?, b: Any?): Boolean = when {
        a is JSONObject && b is JSONObject -> keys(a) == keys(b) && keys(a).all { same(a.opt(it), b.opt(it)) }
        a is JSONArray && b is JSONArray -> a.length() == b.length() && (0 until a.length()).all { same(a.opt(it), b.opt(it)) }
        a is Number && b is Number -> BigDecimal(a.toString()).compareTo(BigDecimal(b.toString())) == 0
        else -> a == b
    }

    // ---------------------------------------------------------------- rows of the type table

    @Test fun scalars() {
        assertEquals(true, BinderyJson.bool(parse("true")))
        assertEquals("héllo \"wörld\" ☃\n\t/", BinderyJson.string(parse("\"héllo \\\"wörld\\\" ☃\\n\\t/\"")))
        assertEquals("héllo ☃", BinderyJson.string(parse("\"h\\u00e9llo \\u2603\"")))
        assertEquals(Int.MIN_VALUE, BinderyJson.int(parse("-2147483648")))
        assertEquals(Int.MAX_VALUE, BinderyJson.int(parse("2147483647")))
        codecError { BinderyJson.int(parse("2147483648")) }
        codecError { BinderyJson.int(parse("1.5")) }
        assertEquals(Long.MAX_VALUE, BinderyJson.long(parse("9223372036854775807")))
        assertEquals(Long.MIN_VALUE, BinderyJson.long(parse("-9223372036854775808")))
        assertEquals("9223372036854775807", json(Long.MAX_VALUE))
        assertEquals(0.1f, BinderyJson.float(parse(json(BinderyJson.writeFloat(0.1f)))))
        assertEquals(3.25f, BinderyJson.float(parse("3.25")))
        assertEquals(Math.PI, BinderyJson.double(parse(json(BinderyJson.writeDouble(Math.PI)))), 0.0)
        assertEquals(Math.PI, BinderyJson.double(parse("3.141592653589793")), 0.0)
        assertEquals(1e-300, BinderyJson.double(parse("1E-300")), 0.0)
        codecError { BinderyJson.writeDouble(Double.NaN) }
        codecError { BinderyJson.writeFloat(Float.POSITIVE_INFINITY) }
        codecError { BinderyJson.double(parse("\"NaN\"")) }
        codecError { BinderyJson.bool(parse("1")) }
    }

    @Test fun decimals() {
        for (s in listOf("0", "-12.34", "79228162514264337593543950335", "0.0000000000000000000000000001", "1234567.891")) {
            assertEquals(s, 0, BinderyJson.decimal(parse("\"$s\"")).compareTo(BigDecimal(s)))
            assertEquals(s, "\"$s\"", json(BinderyJson.writeDecimal(BigDecimal(s))))
        }
        assertEquals(0, BinderyJson.decimal(parse("\"-12.340\"")).compareTo(BigDecimal("-12.34")))
        codecError { BinderyJson.decimal(parse("1.5")) }
        codecError { BinderyJson.decimal(parse("\"abc\"")) }
    }

    @Test fun enums() {
        assertEquals(Mood.Grumpy, BinderyCodec.readMood(parse("\"Grumpy\"")))
        assertEquals("\"Grumpy\"", json(BinderyCodec.writeMood(Mood.Grumpy)))
        codecError { BinderyCodec.readMood(parse("\"Sad\"")) }
        codecError { BinderyCodec.readMood(parse("2")) }
    }

    @Test fun collections() {
        assertEquals(listOf(1, -2, Int.MAX_VALUE), BinderyJson.list(parse("[1,-2,2147483647]")) { BinderyJson.int(it) })
        assertEquals("[1,-2,2147483647]", json(BinderyJson.writeList(listOf(1, -2, Int.MAX_VALUE)) { it }))
        assertEquals("[]", json(BinderyJson.writeList(emptyList<String>()) { it }))
        val prices = BinderyJson.map(parse("{\"eur\":\"0.1\",\"usd\":\"-2\"}")) { BinderyJson.decimal(it) }
        assertEquals(0, prices.getValue("usd").compareTo(BigDecimal(-2)))
        assertArrayEquals(byteArrayOf(0, 1, -2, -1), BinderyJson.bytes(parse("\"AAH+/w==\"")))
        assertEquals("\"AAH+/w==\"", json(BinderyJson.writeBytes(byteArrayOf(0, 1, -2, -1))))
        assertEquals("\"\"", json(BinderyJson.writeBytes(byteArrayOf())))
        codecError { BinderyJson.bytes(parse("\"not base64!\"")) }
        codecError { BinderyJson.list(parse("{}")) { it } }
    }

    @Test fun dates() {
        val date = BinderyJson.instant(parse("\"2026-02-28T23:59:58.123Z\""))
        assertEquals("\"2026-02-28T23:59:58.123Z\"", json(BinderyJson.writeInstant(date)))
        assertEquals(Instant.ofEpochMilli(1772323198123), date)
        assertEquals(Instant.ofEpochSecond(1767268800), BinderyJson.instant(parse("\"2026-01-01T12:00:00Z\"")))
        assertEquals(Instant.ofEpochSecond(1767268800), BinderyJson.instant(parse("\"2026-01-01T13:00:00.000+01:00\"")))
        assertEquals("\"2026-01-01T12:00:00.000Z\"", json(BinderyJson.writeInstant(Instant.ofEpochSecond(1767268800, 999_999))))
        codecError { BinderyJson.instant(parse("\"2026-13-01T00:00:00Z\"")) }

        for (s in listOf("2026-07-01T08:30:00.456+02:00", "2026-07-01T08:30:00.456-02:30", "2026-07-01T08:30:00.000+00:00")) {
            assertEquals(s, "\"$s\"", json(BinderyJson.writeOffsetDateTime(BinderyJson.offsetDateTime(parse("\"$s\"")))))
        }
        assertEquals(-9000, BinderyJson.offsetDateTime(parse("\"2026-07-01T08:30:00.456-02:30\"")).offset.totalSeconds)
    }

    @Test fun guids() {
        val u = UUID.fromString("6F9619FF-8B86-D011-B42D-00C04FC964FF")
        assertEquals("\"6f9619ff-8b86-d011-b42d-00c04fc964ff\"", json(BinderyJson.writeUuid(u)))
        assertEquals(u, BinderyJson.uuid(parse("\"6f9619ff-8b86-d011-b42d-00c04fc964ff\"")))
        codecError { BinderyJson.uuid(parse("\"6f9619ff8b86d011b42d00c04fc964ff\"")) }
    }

    @Test fun dtos() {
        // Exactly what Bindery.Codec.g.cs writes for the golden AllTypes (property order as declared).
        val wire = """
            {"flag":true,"text":"h\u00e9","int32":-2147483648,"int64":9223372036854775807,"single":3.25,"double":3.141592653589793,
            "amount":"79228162514264337593543950335","mood":"Grumpy","maybeInt":null,"maybeText":"","numbers":[1,-2],"words":["a"],
            "items":[{"label":"one","value":"1.5"},{"label":"none","value":null}],"prices":{"eur":"0.0000001"},"blob":"AAH+/w==",
            "when":"2026-02-28T23:59:58.123Z","whenOffset":"2026-07-01T08:30:00.456+02:00","id":"6f9619ff-8b86-d011-b42d-00c04fc964ff",
            "child":{"label":"child","value":"0"},"maybeChild":null}
        """.trimIndent().replace("\n", "")
        val value = BinderyCodec.readAllTypes(JSONObject(wire))
        assertEquals("hé", value.text)
        assertEquals(Long.MAX_VALUE, value.int64)
        assertEquals(BigDecimal("79228162514264337593543950335"), value.amount)
        assertNull(value.maybeInt)
        assertNull(value.maybeChild)
        assertNull(value.items[1].value)
        assertEquals("", value.maybeText)
        assertEquals(Mood.Grumpy, value.mood)
        assertEquals(BigDecimal("0.0000001"), value.prices["eur"])
        val written = BinderyCodec.writeAllTypes(value)
        assertTrue("AllTypes encodes back to the same JSON: $written", same(written, JSONObject(wire)))

        // Missing optional properties decode as null; missing required ones fail; unknown ones are ignored.
        assertNull(BinderyCodec.readNested(JSONObject("{\"label\":\"x\"}")).value)
        codecError { BinderyCodec.readNested(JSONObject("{\"value\":\"1\"}")) }
        codecError { BinderyCodec.readNested(JSONObject("{\"label\":null}")) }
        assertEquals("x", BinderyCodec.readNested(JSONObject("{\"label\":\"x\",\"future\":[1,2]}")).label)
    }
}
