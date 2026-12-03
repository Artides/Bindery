// M0 spike — throwaway code. A second framework that registers into the core.
// Echo module: payload after the routing header is [mode:u8][...]
//   mode 0 → reply from a background queue, mode 1 → reply from the main queue.
// The reply is the whole message, byte for byte.

import Foundation
import BinderyCore

@c public func bnd_register_spike() -> Int32 {
    do {
        try BinderyCore.shared.register(module: "spike", abiVersion: BinderyAbiVersion) { message in
            let headerLen = 1 + Int(message[message.startIndex])
            let mode = message.count > headerLen ? message[message.startIndex + headerLen] : 0
            if mode == 1 {
                DispatchQueue.main.async { BinderyCore.shared.emit(message) }
            } else {
                DispatchQueue.global().async { BinderyCore.shared.emit(message) }
            }
        }
        return 0
    } catch BinderyCoreError.duplicateModule {
        return -2
    } catch {
        return -1
    }
}
