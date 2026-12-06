// Bindery core — fixed C surface (D1, D2). Do not change without bumping BinderyCore.abiVersion.
//
//   int32_t bnd_initialize(const bnd_host_t* host);
//   void    bnd_send(const uint8_t* data, int32_t length);
//
//   typedef struct { int32_t abi_version; void (*on_message)(const uint8_t*, int32_t, void* view); } bnd_host_t;
//
// Buffers are owned by the caller; the callee copies before returning (§3.1).

import Foundation

public typealias BndOnMessage = @convention(c) (UnsafePointer<UInt8>?, Int32, UnsafeMutableRawPointer?) -> Void

/// Return codes of the C surface.
public enum BndResult {
    public static let ok: Int32 = 0
    public static let abiMismatch: Int32 = -1
    public static let duplicateService: Int32 = -2
    public static let invalidArgument: Int32 = -3
}

@c public func bnd_initialize(_ host: UnsafeRawPointer?) -> Int32 {
    guard let host else { return BndResult.invalidArgument }
    let abi = host.load(fromByteOffset: 0, as: Int32.self)
    guard let callback = host.load(fromByteOffset: MemoryLayout<Int>.size, as: BndOnMessage?.self) else {
        return BndResult.invalidArgument
    }
    guard abi == BinderyCore.abiVersion else { return BndResult.abiMismatch }
    BinderyCore.shared.attach(callback)
    return BndResult.ok
}

@c public func bnd_send(_ data: UnsafePointer<UInt8>?, _ length: Int32) {
    let copy = (data != nil && length > 0) ? Data(bytes: data!, count: Int(length)) : Data()
    BinderyCore.shared.receive(copy)
}
