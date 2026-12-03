// Swift side of the wire format (§5.4): one check per row of the type table, plus a full DTO written the way
// the C# codec writes it. Built and run on the Mac by run-tests.sh, against the generated models of the
// Engine golden files (tests/Bindery.Engine.Tests/Golden/swift).

import Foundation
import BinderyCore

nonisolated(unsafe) var failures = 0
nonisolated(unsafe) var checks = 0

func check(_ condition: @autoclosure () throws -> Bool, _ what: String, file: StaticString = #fileID, line: UInt = #line) {
    checks += 1
    do {
        if try !condition() { failures += 1; print("FAIL \(what) (\(file):\(line))") }
    } catch {
        failures += 1; print("FAIL \(what): \(error) (\(file):\(line))")
    }
}

func fails(_ body: () throws -> Void, _ what: String, file: StaticString = #fileID, line: UInt = #line) {
    checks += 1
    do { try body(); failures += 1; print("FAIL \(what): no error (\(file):\(line))") } catch {}
}

/// Encodes a single value as JSON text.
func json<T: Encodable>(_ value: T) throws -> String {
    String(decoding: try BinderyCodec.encode(value), as: UTF8.self)
}

func decode<T: Decodable>(_ type: T.Type, _ text: String) throws -> T {
    try BinderyCodec.decoder.decode(T.self, from: Data(text.utf8))
}

/// JSON documents compared as values (key order and number spelling aside).
func sameJSON(_ a: String, _ b: String) -> Bool {
    guard let x = try? JSONSerialization.jsonObject(with: Data(a.utf8), options: [.fragmentsAllowed]),
          let y = try? JSONSerialization.jsonObject(with: Data(b.utf8), options: [.fragmentsAllowed]) else { return false }
    return NSDictionary(dictionary: ["v": x]).isEqual(to: ["v": y])
}

func roundTrip<T: Codable & Equatable>(_ value: T, _ wire: String, _ what: String, file: StaticString = #fileID, line: UInt = #line) {
    check(try json(value) == wire, "\(what): encodes as \(wire), got \((try? json(value)) ?? "error")", file: file, line: line)
    check(try decode(T.self, wire) == value, "\(what): decodes \(wire)", file: file, line: line)
}

// MARK: Rows of the type table

func scalars() {
    roundTrip(true, "true", "bool")
    roundTrip("héllo \"wörld\" ☃\n\t/", #""héllo \"wörld\" ☃\n\t/""#, "string")
    check(try decode(String.self, #""héllo ☃""#) == "héllo ☃", "string: \\u escapes written by System.Text.Json")
    roundTrip(Int32.min, "-2147483648", "int32 min")
    roundTrip(Int32.max, "2147483647", "int32 max")
    fails({ _ = try decode(Int32.self, "2147483648") }, "int32 overflow is rejected")
    roundTrip(Int64.max, "9223372036854775807", "int64 max (beyond 2^53, exact)")
    roundTrip(Int64.min, "-9223372036854775808", "int64 min")
    check(try decode(Float.self, try json(Float(0.1))) == Float(0.1), "float 0.1 round trip")
    check(try decode(Float.self, "3.25") == 3.25, "float")
    check(try decode(Double.self, try json(Double.pi)) == Double.pi, "double pi round trip")
    check(try decode(Double.self, "3.141592653589793") == Double.pi, "double as written by C#")
    check(try decode(Double.self, "1E-300") == 1e-300, "double exponent")
    fails({ _ = try json(Double.nan) }, "NaN is rejected")
    fails({ _ = try json(Float.infinity) }, "infinity is rejected")
    fails({ _ = try decode(Double.self, #""NaN""#) }, "\"NaN\" is rejected")
}

func decimals() {
    for s in ["0", "-12.34", "79228162514264337593543950335", "0.0000000000000000000000000001", "1234567.891"] {
        check(try decode(BNDDecimal.self, "\"\(s)\"").value == Decimal(string: s, locale: Locale(identifier: "en_US_POSIX"))!, "decimal \(s) decodes")
        check(try json(BNDDecimal(Decimal(string: s, locale: Locale(identifier: "en_US_POSIX"))!)) == "\"\(s)\"", "decimal \(s) encodes exactly")
    }
    check(try decode(BNDDecimal.self, #""-12.340""#).value == Decimal(string: "-12.34")!, "decimal trailing zero (C# keeps the scale)")
    fails({ _ = try decode(BNDDecimal.self, "1.5") }, "decimal as a JSON number is rejected")
    fails({ _ = try decode(BNDDecimal.self, #""abc""#) }, "decimal garbage is rejected")
}

func enums() {
    roundTrip(Mood.grumpy, #""Grumpy""#, "enum by C# member name")
    fails({ _ = try decode(Mood.self, #""Sad""#) }, "unknown enum member is rejected")
    fails({ _ = try decode(Mood.self, "2") }, "enum as a number is rejected")
}

func collections() {
    roundTrip([Int32(1), -2, .max], "[1,-2,2147483647]", "array")
    roundTrip([String](), "[]", "empty list")
    check(try decode([String: BNDDecimal].self, #"{"eur":"0.1","usd":"-2"}"#)["usd"]?.value == -2, "dictionary with string keys")
    roundTrip(Data([0, 1, 254, 255]), #""AAH+/w==""#, "bytes as base64")
    roundTrip(Data(), #""""#, "empty bytes")
    fails({ _ = try decode(Data.self, #""not base64!""#) }, "invalid base64 is rejected")
}

func dates() {
    let wire = #""2026-02-28T23:59:58.123Z""#
    let date = try! decode(BNDDate.self, wire)
    check(try json(date) == wire, "DateTime round trip in UTC with milliseconds")
    check(abs(date.value.timeIntervalSince1970 - 1772323198.123) < 0.0005, "DateTime instant")
    check(try decode(BNDDate.self, #""2026-01-01T12:00:00Z""#).value.timeIntervalSince1970 == 1767268800, "DateTime without fraction")
    check(try decode(BNDDate.self, #""2026-01-01T13:00:00.000+01:00""#).value.timeIntervalSince1970 == 1767268800, "DateTime with an offset is converted to UTC")
    fails({ _ = try decode(BNDDate.self, #""2026-13-01T00:00:00Z""#) }, "invalid date is rejected")

    for s in ["2026-07-01T08:30:00.456+02:00", "2026-07-01T08:30:00.456-02:30", "2026-07-01T08:30:00.000+00:00"] {
        let dto = try! decode(BNDDateTimeOffset.self, "\"\(s)\"")
        check(try json(dto) == "\"\(s)\"", "DateTimeOffset \(s) keeps the offset")
    }
    check(try decode(BNDDateTimeOffset.self, #""2026-07-01T08:30:00.456-02:30""#).offsetSeconds == -9000, "DateTimeOffset offset seconds")
}

func guids() {
    let u = UUID(uuidString: "6F9619FF-8B86-D011-B42D-00C04FC964FF")!
    check(try json(BNDGuid(u)) == #""6f9619ff-8b86-d011-b42d-00c04fc964ff""#, "Guid lower case, format D")
    check(try decode(BNDGuid.self, #""6f9619ff-8b86-d011-b42d-00c04fc964ff""#).value == u, "Guid decodes lower case")
    fails({ _ = try decode(BNDGuid.self, #""6f9619ff8b86d011b42d00c04fc964ff""#) }, "Guid without dashes is rejected")
}

func dtos() {
    // Exactly what Bindery.Codec.g.cs writes for the golden AllTypes (property order as declared).
    let wire = """
    {"flag":true,"text":"h\\u00e9","int32":-2147483648,"int64":9223372036854775807,"single":3.25,"double":3.141592653589793,\
    "amount":"79228162514264337593543950335","mood":"Grumpy","maybeInt":null,"maybeText":"","numbers":[1,-2],"words":["a"],\
    "items":[{"label":"one","value":"1.5"},{"label":"none","value":null}],"prices":{"eur":"0.0000001"},"blob":"AAH+/w==",\
    "when":"2026-02-28T23:59:58.123Z","whenOffset":"2026-07-01T08:30:00.456+02:00","id":"6f9619ff-8b86-d011-b42d-00c04fc964ff",\
    "child":{"label":"child","value":"0"},"maybeChild":null}
    """
    do {
        let value = try decode(AllTypes.self, wire)
        check(value.text == "hé" && value.int64 == .max && value.amount == Decimal(string: "79228162514264337593543950335")!, "AllTypes scalars")
        check(value.maybeInt == nil && value.maybeChild == nil && value.items[1].value == nil, "AllTypes nulls")
        check(value.mood == .grumpy && value.prices["eur"] == Decimal(string: "0.0000001")!, "AllTypes enum and dictionary")
        check(sameJSON(try json(value), wire), "AllTypes encodes back to the same JSON: \((try? json(value)) ?? "")")
    } catch {
        failures += 1; print("FAIL AllTypes decode: \(error)")
    }
    // Missing optional properties decode as nil; missing required ones fail.
    check(try decode(Nested.self, #"{"label":"x"}"#).value == nil, "missing optional property")
    fails({ _ = try decode(Nested.self, #"{"value":"1"}"#) }, "missing required property is rejected")
    check(try decode(Nested.self, #"{"label":"x","future":[1,2]}"#).label == "x", "unknown properties are ignored")
}

// MARK: Envelope

func envelopes() {
    let reply = try! decode(PayloadProbe.self, #"{"v":1,"t":"res","id":7,"s":"ok","p":{"label":"x","value":"2"}}"#)
    check(reply.p.label == "x", "payload of a response envelope")
    check(try BinderyCodec.decodeResult(Int32.self, from: Data(#"{"v":1,"t":"res","id":1,"s":"ok","p":42}"#.utf8)) == 42, "decodeResult")
    fails({ _ = try BinderyCodec.decodeResult(Int32.self, from: Data(#"{"v":1,"t":"res","id":1,"s":"ok","p":"x"}"#.utf8)) }, "wrong result type is a codec error")
}

struct PayloadProbe: Decodable { var p: Nested }

@main
struct CodecTests {
    static func main() {
        scalars(); decimals(); enums(); collections(); dates(); guids(); dtos(); envelopes()
        print("\(checks - failures)/\(checks) checks passed")
        exit(failures == 0 ? 0 : 1)
    }
}
