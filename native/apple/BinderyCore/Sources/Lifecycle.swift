// Bindery core — lifecycle hooks forwarded by the host app (§4.5).
//
// The host forwards URLs and push events through BinderyLifecycle in .NET. MAUI apps can register
// URL forwarding with UseBinderyLifecycle. Events arrive as requests to the reserved service "bindery/lifecycle",
// so the fixed C surface does not grow.

import Foundation

struct LifecycleDispatcher: BinderyServiceDispatcher {
    static let serviceId = "bindery/lifecycle"

    private struct OpenUrlArgs: Decodable { var url: String }
    private struct PushTokenArgs: Decodable { var token: Data }
    private struct PushTokenErrorArgs: Decodable { var message: String }

    func dispatch(_ call: BinderyCall) async throws -> BinderyReply {
        let observers = BinderyCore.shared.observers
        switch call.method {
        case "openUrl":
            let args = try call.arguments(OpenUrlArgs.self)
            guard let url = URL(string: args.url) else { throw BinderyError.codec("'\(args.url)' is not a URL") }
            let handled = await MainActor.run {
                // Every observer sees the URL; the result says whether any of them handled it.
                observers.map { $0.openURL(url) }.contains(true)
            }
            return try .encode(handled)
        case "pushToken":
            let args = try call.arguments(PushTokenArgs.self)
            await MainActor.run { observers.forEach { $0.didRegisterForRemoteNotifications(deviceToken: args.token) } }
            return .empty
        case "pushTokenError":
            let args = try call.arguments(PushTokenErrorArgs.self)
            await MainActor.run { observers.forEach { $0.didFailToRegisterForRemoteNotifications(message: args.message) } }
            return .empty
        case "remoteNotification":
            let payload = UncheckedBox(try Self.userInfo(call)) // JSON values: never mutated after parsing
            await MainActor.run { observers.forEach { $0.didReceiveRemoteNotification(payload.value) } }
            return .empty
        default:
            throw BinderyError.notImplemented
        }
    }

    /// The `userInfo` JSON object of the request, as the dictionary UIKit would deliver.
    private static func userInfo(_ call: BinderyCall) throws -> [AnyHashable: Any] {
        guard let root = try? JSONSerialization.jsonObject(with: call.message) as? [String: Any],
              let p = root["p"] as? [String: Any] else { throw BinderyError.codec("remoteNotification: missing payload") }
        return (p["userInfo"] as? [String: Any]) ?? [:]
    }
}

private struct UncheckedBox<T>: @unchecked Sendable {
    let value: T
    init(_ value: T) { self.value = value }
}
