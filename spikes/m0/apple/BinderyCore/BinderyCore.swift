// M0 spike — throwaway code. Generic bridge core.
//
// Fixed C surface (D1):
//   int32_t bnd_initialize(const bnd_host_t* host);
//   void    bnd_send(const uint8_t* data, int32_t length);
// bnd_host_t layout: { int32_t abi_version; /* pad */ void (*on_message)(const uint8_t*, int32_t); }
//
// Spike routing: message = [nameLen:u8][moduleName:utf8][payload...]

import Foundation

public typealias BndOnMessage = @convention(c) (UnsafePointer<UInt8>?, Int32) -> Void

public let BinderyAbiVersion: Int32 = 1

public enum BinderyCoreError: Error {
    case abiMismatch(module: String, expected: Int32, actual: Int32)
    case duplicateModule(String)
}

public final class BinderyCore: @unchecked Sendable {
    public static let shared = BinderyCore()

    private let lock = NSLock()
    private var onMessage: BndOnMessage?
    private var modules: [String: @Sendable (Data) -> Void] = [:]
    private let inbound = DispatchQueue(label: "bindery.core.inbound", attributes: .concurrent)

    /// Called by generated module code (bnd_register_<module>).
    public func register(module name: String, abiVersion: Int32, handler: @escaping @Sendable (Data) -> Void) throws {
        guard abiVersion == BinderyAbiVersion else {
            throw BinderyCoreError.abiMismatch(module: name, expected: BinderyAbiVersion, actual: abiVersion)
        }
        lock.lock(); defer { lock.unlock() }
        guard modules[name] == nil else { throw BinderyCoreError.duplicateModule(name) }
        modules[name] = handler
    }

    /// Sends a message to the managed side. The buffer is only borrowed for the duration of the call.
    public func emit(_ message: Data) {
        lock.lock(); let cb = onMessage; lock.unlock()
        guard let cb else { return }
        message.withUnsafeBytes { raw in
            cb(raw.bindMemory(to: UInt8.self).baseAddress, Int32(raw.count))
        }
    }

    fileprivate func initialize(abi: Int32, callback: BndOnMessage) -> Int32 {
        guard abi == BinderyAbiVersion else { return -1 }
        lock.lock(); onMessage = callback; lock.unlock()
        return 0
    }

    fileprivate func receive(_ message: Data) {
        // Never block the caller: copy already done, route asynchronously.
        inbound.async { [self] in
            guard let nameLen = message.first, message.count >= 1 + Int(nameLen) else { return }
            let name = String(decoding: message[1 ..< 1 + Int(nameLen)], as: UTF8.self)
            lock.lock(); let handler = modules[name]; lock.unlock()
            handler?(message)
        }
    }
}

@c public func bnd_initialize(_ host: UnsafeRawPointer?) -> Int32 {
    guard let host else { return -2 }
    let abi = host.load(fromByteOffset: 0, as: Int32.self)
    let fn = host.load(fromByteOffset: MemoryLayout<Int>.size, as: BndOnMessage?.self)
    guard let fn else { return -3 }
    return BinderyCore.shared.initialize(abi: abi, callback: fn)
}

@c public func bnd_send(_ data: UnsafePointer<UInt8>?, _ length: Int32) {
    let copy = (data != nil && length > 0) ? Data(bytes: data!, count: Int(length)) : Data()
    BinderyCore.shared.receive(copy)
}
