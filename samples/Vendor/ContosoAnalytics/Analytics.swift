// A stand-in third-party SDK, shipped as a dynamic XCFramework with its own privacy manifest.
import Foundation

public final class Analytics: @unchecked Sendable {
    public static let shared = Analytics()
    public static let version = "2.4.0"

    private let lock = NSLock()
    private var events: [String] = []

    private init() {}

    /// Records an event and returns how many events were recorded so far.
    @discardableResult
    public func track(_ event: String) -> Int {
        lock.withLock {
            events.append(event)
            return events.count
        }
    }
}
