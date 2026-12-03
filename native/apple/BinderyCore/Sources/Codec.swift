// Bindery core — wire types shared by generated code (§5.4).
// The wire format is identical in C#, Swift and Kotlin.

import Foundation

public enum BinderyCodec {
    public static let decoder: JSONDecoder = {
        let d = JSONDecoder()
        d.dataDecodingStrategy = .base64
        d.nonConformingFloatDecodingStrategy = .throw
        return d
    }()

    public static let encoder: JSONEncoder = {
        let e = JSONEncoder()
        e.dataEncodingStrategy = .base64
        e.nonConformingFloatEncodingStrategy = .throw
        e.outputFormatting = [.withoutEscapingSlashes]
        return e
    }()

    public static func encode<T: Encodable>(_ value: T) throws -> Data {
        do { return try encoder.encode(value) } catch { throw BinderyError.codec("\(error)") }
    }

    /// Decodes the `p` of a response envelope (calls to .NET services).
    public static func decodeResult<T: Decodable>(_ type: T.Type, from envelope: Data) throws -> T {
        do { return try decoder.decode(PayloadEnvelope<T>.self, from: envelope).p } catch { throw BinderyError.codec("\(error)") }
    }

    static let rfc3339Formatter: ISO8601DateFormatter = {
        let f = ISO8601DateFormatter()
        f.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        return f
    }()

    static let rfc3339NoFraction: ISO8601DateFormatter = {
        let f = ISO8601DateFormatter()
        f.formatOptions = [.withInternetDateTime]
        return f
    }()

    static func parseDate(_ s: String) -> Date? {
        rfc3339Formatter.date(from: s) ?? rfc3339NoFraction.date(from: s)
    }
}

/// `decimal` ⇄ JSON string in invariant culture.
public struct BNDDecimal: Codable, Hashable, Sendable {
    public var value: Decimal
    public init(_ value: Decimal) { self.value = value }

    public init(from decoder: Decoder) throws {
        let s = try decoder.singleValueContainer().decode(String.self)
        guard let d = Decimal(string: s, locale: Locale(identifier: "en_US_POSIX")) else {
            throw BinderyError.codec("'\(s)' is not a valid decimal")
        }
        value = d
    }

    public func encode(to encoder: Encoder) throws {
        var c = encoder.singleValueContainer()
        var v = value
        try c.encode(NSDecimalString(&v, Locale(identifier: "en_US_POSIX")))
    }
}

/// `DateTime` ⇄ RFC 3339 in UTC with `Z`, millisecond precision.
public struct BNDDate: Codable, Hashable, Sendable {
    public var value: Date
    public init(_ value: Date) { self.value = value }

    public init(from decoder: Decoder) throws {
        let s = try decoder.singleValueContainer().decode(String.self)
        guard let d = BinderyCodec.parseDate(s) else { throw BinderyError.codec("'\(s)' is not an RFC 3339 date") }
        value = d
    }

    public func encode(to encoder: Encoder) throws {
        var c = encoder.singleValueContainer()
        try c.encode(BinderyCodec.rfc3339Formatter.string(from: value))
    }
}

/// `DateTimeOffset`: an instant plus an offset in seconds; RFC 3339 with offset on the wire.
public struct BNDDateTimeOffset: Codable, Hashable, Sendable {
    public var date: Date
    public var offsetSeconds: Int

    public init(date: Date, offsetSeconds: Int) {
        self.date = date
        self.offsetSeconds = offsetSeconds
    }

    public init(from decoder: Decoder) throws {
        let s = try decoder.singleValueContainer().decode(String.self)
        guard let d = BinderyCodec.parseDate(s) else { throw BinderyError.codec("'\(s)' is not an RFC 3339 date") }
        date = d
        offsetSeconds = BNDDateTimeOffset.offset(of: s)
    }

    public func encode(to encoder: Encoder) throws {
        let f = ISO8601DateFormatter()
        f.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        f.timeZone = TimeZone(secondsFromGMT: offsetSeconds) ?? TimeZone(identifier: "UTC")!
        var s = f.string(from: date)
        if offsetSeconds == 0, s.hasSuffix("Z") { s.removeLast(); s += "+00:00" }
        var c = encoder.singleValueContainer()
        try c.encode(s)
    }

    static func offset(of s: String) -> Int {
        if s.hasSuffix("Z") || s.hasSuffix("z") { return 0 }
        let tail = s.suffix(6) // ±HH:MM
        guard tail.count == 6, let sign = tail.first, sign == "+" || sign == "-",
              let h = Int(tail.dropFirst().prefix(2)), let m = Int(tail.suffix(2)) else { return 0 }
        return (sign == "-" ? -1 : 1) * (h * 3600 + m * 60)
    }
}

/// `Guid` ⇄ 36 lower-case characters.
public struct BNDGuid: Codable, Hashable, Sendable {
    public var value: UUID
    public init(_ value: UUID) { self.value = value }

    public init(from decoder: Decoder) throws {
        let s = try decoder.singleValueContainer().decode(String.self)
        guard let u = UUID(uuidString: s) else { throw BinderyError.codec("'\(s)' is not a GUID") }
        value = u
    }

    public func encode(to encoder: Encoder) throws {
        var c = encoder.singleValueContainer()
        try c.encode(value.uuidString.lowercased())
    }
}

/// Used for methods without a return value and for empty argument lists.
public struct BNDEmpty: Codable, Sendable {
    public init() {}
}
