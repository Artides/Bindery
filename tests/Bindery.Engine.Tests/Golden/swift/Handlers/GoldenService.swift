import Foundation
import BinderyCore

/// Native implementation of `Contoso.Golden.IGoldenService` (`contoso.golden/golden`).
/// This file is yours: Bindery created it once and will never change it.
final class GoldenService: GoldenServiceProtocol {
    private let context: BinderyContext

    init(context: BinderyContext) {
        self.context = context
    }

    func echo(value: AllTypes) async throws -> AllTypes {
        throw BinderyError.notImplemented
    }

    func ping() async throws {
        throw BinderyError.notImplemented
    }

    func count(to: Int32) -> AsyncThrowingStream<Int32, Error> {
        AsyncThrowingStream { $0.finish(throwing: BinderyError.notImplemented) }
    }

    @MainActor func ask(question: String) async throws -> String? {
        throw BinderyError.notImplemented
    }

    func mark(label: String) throws {
        throw BinderyError.notImplemented
    }

    func describe(value: AllTypes) throws -> Nested {
        throw BinderyError.notImplemented
    }

    @MainActor func measure(width: Int32) throws -> Int32 {
        throw BinderyError.notImplemented
    }
}
