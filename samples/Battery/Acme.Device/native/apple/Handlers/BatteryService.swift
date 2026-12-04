import Foundation
import UIKit
import BinderyCore

final class BatteryService: BatteryServiceProtocol {
    private let context: BinderyContext

    init(context: BinderyContext) {
        self.context = context
    }

    func getState() async throws -> BatteryState {
        await MainActor.run { Self.read() }
    }

    func watch(intervalMs: Int32) -> AsyncThrowingStream<BatteryState, Error> {
        AsyncThrowingStream { continuation in
            let producer = Task {
                while !Task.isCancelled {
                    continuation.yield(await MainActor.run { Self.read() })
                    do {
                        try await Task.sleep(nanoseconds: UInt64(max(1, intervalMs)) * 1_000_000)
                    } catch {
                        break
                    }
                }
                continuation.finish()
            }
            // The .NET caller stopped (break, cancellation): stop producing.
            continuation.onTermination = { _ in producer.cancel() }
        }
    }

    @MainActor func confirm(title: String, message: String) async throws -> Bool {
        guard let top = context.topViewController else {
            throw BinderyError(code: "noWindow", message: "No window to present from")
        }
        return await withCheckedContinuation { done in
            let alert = UIAlertController(title: title, message: message, preferredStyle: .alert)
            alert.addAction(UIAlertAction(title: "OK", style: .default) { _ in done.resume(returning: true) })
            alert.addAction(UIAlertAction(title: "Annulla", style: .cancel) { _ in done.resume(returning: false) })
            top.present(alert, animated: true)
        }
    }

    @MainActor private static func read() -> BatteryState {
        let device = UIDevice.current
        device.isBatteryMonitoringEnabled = true
        let status: ChargeStatus = switch device.batteryState {
        case .charging: .charging
        case .unplugged: .discharging
        case .full: .full
        default: .unknown
        }
        return BatteryState(level: Double(device.batteryLevel), status: status, readAt: Date())
    }
}
