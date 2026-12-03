import Foundation
import BinderyCore

/// Native implementation of `Contoso.Greeter.IGreeterService` (`contoso.greeter/greeter`).
/// This file is yours: Bindery created it once and will never change it.
final class GreeterService: GreeterServiceProtocol {
    private let context: BinderyContext

    init(context: BinderyContext) {
        self.context = context
    }

    func greet(request: GreetingRequest) async throws -> Greeting {
        let salutation: String
        switch request.mood {
        case .neutral: salutation = "Hello"
        case .happy: salutation = "Hi there"
        case .grumpy: salutation = "Oh, it's you"
        }
        let suffix = request.locale.map { " (\($0))" } ?? ""
        let text = "\(salutation), \(request.name)!\(suffix)"
        return Greeting(text: text, createdAt: Date(), length: Int32(text.count))
    }

    func add(a: Int32, b: Int32) async throws -> Int32 {
        let (sum, overflow) = a.addingReportingOverflow(b)
        if overflow {
            throw BinderyError(code: "overflow", message: "\(a) + \(b) overflows Int32", details: ["a": "\(a)", "b": "\(b)"])
        }
        return sum
    }

    func fail(code: String, message: String) async throws {
        throw BinderyError(code: code, message: message, details: ["source": "swift"])
    }

    // Deliberately left as the scaffold: it exercises the notImplemented status.
    func notImplementedYet() async throws -> String {
        throw BinderyError.notImplemented
    }

    func echo(value: AllTypes) async throws -> AllTypes {
        value
    }
}
