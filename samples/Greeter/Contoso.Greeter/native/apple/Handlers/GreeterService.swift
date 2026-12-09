import Foundation
import UIKit
import BinderyCore
import ContosoAnalytics
import ContosoCrypto
import RealModule

/// Native implementation of `Contoso.Greeter.IGreeterService` (`contoso.greeter/greeter`).
/// This file is yours: Bindery created it once and will never change it.
final class GreeterService: GreeterServiceProtocol, BinderyLifecycleObserver, @unchecked Sendable {
    private let context: BinderyContext
    private let lock = NSLock()
    private var handlersCancelled: Int32 = 0
    private var streamsStopped: Int32 = 0
    private var lastURL: String?

    init(context: BinderyContext) {
        self.context = context
    }

    private final class PanelLabel: UILabel {}

    @MainActor
    func createPanel() async throws -> UIView {
        let label = PanelLabel()
        label.text = "Created in Swift"
        label.textAlignment = .center
        label.backgroundColor = .systemBackground
        return label
    }

    // MARK: Request/response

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

    // MARK: Events

    func count(count: Int32) -> AsyncThrowingStream<Int32, Error> {
        AsyncThrowingStream { continuation in
            for i in 0..<count { continuation.yield(i) }
            continuation.finish()
        }
    }

    func failingCount(failAfter: Int32) -> AsyncThrowingStream<Int32, Error> {
        AsyncThrowingStream { continuation in
            for i in 0..<failAfter { continuation.yield(i) }
            continuation.finish(throwing: BinderyError(code: "streamFailed", message: "failed after \(failAfter) items"))
        }
    }

    func tick(intervalMs: Int32) -> AsyncThrowingStream<Int32, Error> {
        AsyncThrowingStream { continuation in
            let producer = Task {
                var i: Int32 = 0
                while !Task.isCancelled {
                    continuation.yield(i)
                    i += 1
                    try? await Task.sleep(nanoseconds: UInt64(intervalMs) * 1_000_000)
                }
            }
            continuation.onTermination = { [self] reason in
                producer.cancel()
                if case .cancelled = reason { lock.withLock { streamsStopped += 1 } }
            }
        }
    }

    // MARK: Cancellation

    func waitForCancellation() async throws {
        do {
            try await Task.sleep(nanoseconds: 60 * 1_000_000_000)
        } catch is CancellationError {
            lock.withLock { handlersCancelled += 1 }
            throw CancellationError()
        }
    }

    func cancellationReport() async throws -> CancellationReport {
        lock.withLock { CancellationReport(handlersCancelled: handlersCancelled, streamsStopped: streamsStopped) }
    }

    // MARK: Reverse services

    func greetCurrentUser() async throws -> String {
        let name = try await GreeterHostClient.shared.getUserName()
        return "Hello, \(name)!"
    }

    func checkedDouble(value: Int32) async throws -> Int32 {
        // A typed error thrown by the .NET host arrives here as BinderyError and goes back unchanged.
        let validated = try await GreeterHostClient.shared.validate(value: value)
        return validated * 2
    }

    // MARK: Threading and UI context

    func addNow(a: Int32, b: Int32) throws -> Int32 { a + b }

    func failNow(code: String, message: String) throws {
        throw BinderyError(code: code, message: message, details: ["source": "swift"])
    }

    func isOnMainThreadNow() throws -> Bool { Thread.isMainThread }

    @MainActor func isOnMainThreadSynchronized() throws -> Bool { Thread.isMainThread }

    @MainActor func isOnMainThread() async throws -> Bool {
        Thread.isMainThread
    }

    func isOnMainThreadUnannotated() async throws -> Bool {
        Thread.isMainThread
    }

    @MainActor func presentAndDismiss(title: String) async throws -> String {
        let controller = UIViewController()
        controller.title = title
        controller.view.backgroundColor = .systemTeal
        try await context.present(controller, animated: false)
        guard context.topViewController === controller else {
            throw BinderyError(code: "notPresented", message: "the controller is not the top-most one")
        }
        await context.dismiss(controller, animated: false)
        return controller.title ?? ""
    }

    // Android only: activity results and runtime permissions have no iOS counterpart (§4.5).
    func activityResult(value: String) async throws -> String {
        throw BinderyError.notImplemented
    }

    func requestPermissions(permissions: [String]) async throws -> [String: Bool] {
        throw BinderyError.notImplemented
    }

    // MARK: Lifecycle

    func openURL(_ url: URL) -> Bool {
        guard url.scheme == "greeter" else { return false }
        lock.withLock { lastURL = url.absoluteString }
        return true
    }

    func lastOpenedUrl() async throws -> String? {
        lock.withLock { lastURL }
    }

    // MARK: Native dependencies

    func track(eventName: String) async throws -> Int32 {
        Int32(Analytics.shared.track(eventName))
    }

    func checksum(data: Data) async throws -> Int64 {
        Int64(Crypto.checksum([UInt8](data)))
    }

    func hypotenuse(a: Double, b: Double) async throws -> Double {
        Double.hypot(a, b)
    }

    func vendorVersions() async throws -> VendorVersions {
        VendorVersions(analytics: Analytics.version, crypto: Crypto.version)
    }

    func renderMarkdown(markdown: String) async throws -> String {
        String(try AttributedString(markdown: markdown).characters)
    }
}
