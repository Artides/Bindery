// Bindery core — UI context and lifecycle hub (§4.5).

import Foundation
#if canImport(UIKit)
import UIKit
#endif

/// Given to every handler: the current UI context, computed by the core.
public final class BinderyContext: @unchecked Sendable {
    public static let shared = BinderyContext()
    private init() {}

    #if canImport(UIKit)
    /// The foreground-active window scene; on iPad with several windows, the first active one (R12).
    @MainActor public var activeScene: UIWindowScene? {
        let scenes = UIApplication.shared.connectedScenes.compactMap { $0 as? UIWindowScene }
        return scenes.first { $0.activationState == .foregroundActive }
            ?? scenes.first { $0.activationState == .foregroundInactive }
            ?? scenes.first
    }

    @MainActor public var keyWindow: UIWindow? {
        activeScene?.windows.first { $0.isKeyWindow } ?? activeScene?.windows.first
    }

    /// The top-most presented view controller of the key window.
    @MainActor public var topViewController: UIViewController? {
        var top = keyWindow?.rootViewController
        while true {
            if let presented = top?.presentedViewController { top = presented; continue }
            if let nav = top as? UINavigationController, let visible = nav.visibleViewController { top = visible; continue }
            if let tab = top as? UITabBarController, let selected = tab.selectedViewController { top = selected; continue }
            return top
        }
    }
    #endif
}

/// Optional protocol for handlers that need lifecycle hooks. The host app forwards the events
/// (one line per hook, or none with Bindery.Maui).
public protocol BinderyLifecycleObserver: AnyObject {
    func onStart()
    func openURL(_ url: URL) -> Bool
    func didRegisterForRemoteNotifications(deviceToken: Data)
    func didReceiveRemoteNotification(_ userInfo: [AnyHashable: Any])
}

public extension BinderyLifecycleObserver {
    func onStart() {}
    func openURL(_ url: URL) -> Bool { false }
    func didRegisterForRemoteNotifications(deviceToken: Data) {}
    func didReceiveRemoteNotification(_ userInfo: [AnyHashable: Any]) {}
}
