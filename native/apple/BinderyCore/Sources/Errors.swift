// Bindery core — errors that cross the boundary (§4.3).

import Foundation

/// Thrown by a handler to report a typed error. Arrives in .NET as `NativeServiceException`
/// with the same `code`, `message` and `details`.
public struct BinderyError: Error, CustomStringConvertible, Sendable {
    public enum Kind: Sendable { case service, notImplemented, protocolError }

    public let kind: Kind
    public let code: String
    public let message: String
    public let details: [String: String]

    public init(code: String, message: String, details: [String: String] = [:]) {
        self.kind = .service
        self.code = code
        self.message = message
        self.details = details
    }

    init(protocolCode: String, message: String) {
        self.kind = .protocolError
        self.code = protocolCode
        self.message = message
        self.details = [:]
    }

    private init(kind: Kind, code: String, message: String) {
        self.kind = kind
        self.code = code
        self.message = message
        self.details = [:]
    }

    /// The initial body of a scaffolded handler. Arrives as `NativeMethodNotImplementedException`.
    public static let notImplemented = BinderyError(kind: .notImplemented, code: "notImplemented", message: "not implemented")

    /// A value that cannot be encoded or decoded (BND9004).
    public static func codec(_ message: String) -> BinderyError {
        BinderyError(protocolCode: "BND9004", message: message)
    }

    public var description: String { "\(code): \(message)" }
}
