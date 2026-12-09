// Bindery core — router, request dispatch, event streams, cancellation and calls to .NET services.

import Foundation
#if canImport(UIKit)
import UIKit

/// Holds the view strongly while the reply travels to the transport.
public struct BinderyView: @unchecked Sendable {
    fileprivate let view: UIView

    public init(_ view: UIView) { self.view = view }
}
#endif

/// A request delivered to a generated dispatcher.
public struct BinderyCall: @unchecked Sendable {
    public let id: Int64
    public let service: String
    public let method: String
    let message: Data

    /// Decodes the `p` object of the request into the generated argument struct.
    public func arguments<A: Decodable>(_ type: A.Type) throws -> A {
        do {
            return try BinderyCodec.decoder.decode(PayloadEnvelope<A>.self, from: message).p
        } catch let error as BinderyError {
            throw error
        } catch {
            throw BinderyError.codec("\(service).\(method): \(error)")
        }
    }
}

/// What a dispatcher produces for a request.
public enum BinderyReply: Sendable {
    case empty
    /// The encoded JSON of the return value.
    case value(Data)
#if canImport(UIKit)
    case nativeView(BinderyView)
#endif
    /// Encoded JSON elements of an event stream.
    case stream(AsyncThrowingStream<Data, Error>)

    public static func encode<T: Encodable>(_ value: T) throws -> BinderyReply {
        .value(try BinderyCodec.encode(value))
    }

    /// Encodes each element of a handler stream; `wire` maps it to its wire representation.
    public static func stream<T, W: Encodable>(_ source: AsyncThrowingStream<T, Error>,
                                                _ wire: @escaping @Sendable (T) -> W) -> BinderyReply {
        .stream(AsyncThrowingStream<Data, Error> { continuation in
            let task = Task {
                do {
                    for try await element in source {
                        continuation.yield(try BinderyCodec.encode(wire(element)))
                    }
                    continuation.finish()
                } catch {
                    continuation.finish(throwing: error)
                }
            }
            continuation.onTermination = { _ in task.cancel() }
        })
    }
}

/// Generated per service: decodes arguments, calls the handler, encodes the result.
public protocol BinderyServiceDispatcher: Sendable {
    func dispatch(_ call: BinderyCall) async throws -> BinderyReply
}

/// Adopted by the generated dispatcher of a service with synchronous methods.
/// The core calls it on the thread that sent the request and answers before `bnd_send` returns.
public protocol BinderySynchronousDispatcher {
    func dispatchSynchronously(_ call: BinderyCall) throws -> BinderyReply
}

/// Synchronous access to the main thread for `[MainThread]` synchronous methods.
public enum BinderyMainThread {
    /// Runs `body` on the main thread and returns when it has finished: inline when already there,
    /// otherwise through the main queue while the calling thread waits.
    public static func sync<T: Sendable>(_ body: @MainActor () throws -> T) rethrows -> T {
        if Thread.isMainThread { return try MainActor.assumeIsolated(body) }
        return try DispatchQueue.main.sync { try MainActor.assumeIsolated(body) }
    }
}

public final class BinderyCore: @unchecked Sendable {
    /// ABI of the C surface and of generated modules.
    public static let abiVersion: Int32 = 1

    public static let shared = BinderyCore()

    private let lock = NSLock()
    private var callback: BndOnMessage?
    private var services: [String: BinderyServiceDispatcher] = [:]
    private var modules: [String: Set<String>] = [:]
    private var running: [Int64: Task<Void, Never>] = [:]           // inbound requests by id
    private var pending: [Int64: PendingCall] = [:]                 // outbound requests by id
    private var nextId: Int64 = 0
    private var lifecycleObservers: [BinderyLifecycleObserver] = []

    private init() {
        services[LifecycleDispatcher.serviceId] = LifecycleDispatcher()
    }

    // MARK: Registration

    /// Called by `bnd_register_<module>`. Returns a `BndResult` code.
    public func register(module: String, abiVersion: Int32, services newServices: [String: BinderyServiceDispatcher]) -> Int32 {
        guard abiVersion == BinderyCore.abiVersion else { return BndResult.abiMismatch }
        lock.lock(); defer { lock.unlock() }
        if modules[module] != nil { return BndResult.ok } // idempotent per module
        for id in newServices.keys where services[id] != nil {
            let owner = modules.first { $0.value.contains(id) }?.key ?? "?"
            NSLog("Bindery BND9002: Service ID '%@' is registered by both '%@' and '%@'", id, owner, module)
            return BndResult.duplicateService
        }
        services.merge(newServices) { a, _ in a }
        modules[module] = Set(newServices.keys)
        return BndResult.ok
    }

    /// Called by generated registration code for handlers that adopt `BinderyLifecycleObserver`.
    public func addLifecycleObserver(_ observer: BinderyLifecycleObserver) {
        lock.withLock { lifecycleObservers.append(observer) }
        observer.onStart()
    }

    func attach(_ cb: @escaping BndOnMessage) {
        lock.withLock { callback = cb }
    }

    var observers: [BinderyLifecycleObserver] {
        lock.lock(); defer { lock.unlock() }
        return lifecycleObservers
    }

    // MARK: Transport

    private func emit(_ message: Data, view: UnsafeMutableRawPointer? = nil) {
        let cb = lock.withLock { callback }
        guard let cb else { return }
        message.withUnsafeBytes { raw in
            cb(raw.bindMemory(to: UInt8.self).baseAddress, Int32(raw.count), view)
        }
    }

    func receive(_ message: Data) {
        let header: EnvelopeHeader
        do {
            header = try BinderyCodec.decoder.decode(EnvelopeHeader.self, from: message)
        } catch {
            NSLog("Bindery BND9003: dropped malformed message: %@", "\(error)")
            return
        }
        guard header.v == EnvelopeWriter.protocolVersion else {
            emit(EnvelopeWriter.status("res", id: header.id, status: "protocolError",
                                       error: EnvelopeError(code: "BND9001", message: "unsupported protocol version \(header.v)")))
            return
        }
        switch header.t {
        case .req: startRequest(header, message)
        case .call: runInline(header, message)
        case .cancel: cancelRequest(header.id)
        case .res, .end: completePending(header, message)
        case .evt: break // .NET services do not produce streams in the MVP
        }
    }

    // MARK: Inbound requests (.NET → native)

    private func startRequest(_ header: EnvelopeHeader, _ message: Data) {
        let id = header.id
        let service = header.svc ?? ""
        let method = header.m ?? ""
        let dispatcher = lock.withLock { services[service] }
        guard let dispatcher else {
            emit(EnvelopeWriter.status("res", id: id, status: "notImplemented"))
            return
        }
        let call = BinderyCall(id: id, service: service, method: method, message: message)
        // Created under the lock: a fast task cannot remove its entry before it is stored,
        // and a cancel always finds the task.
        lock.withLock {
            running[id] = Task.detached { [self] in
                await self.run(call, dispatcher)
                self.lock.withLock { _ = self.running.removeValue(forKey: id) }
            }
        }
    }

    /// A synchronous request: no task, no hop. The handler runs on the sender's thread and the response
    /// leaves before `bnd_send` returns, so the sender never waits on another thread.
    private func runInline(_ header: EnvelopeHeader, _ message: Data) {
        let call = BinderyCall(id: header.id, service: header.svc ?? "", method: header.m ?? "", message: message)
        guard let dispatcher = lock.withLock({ services[call.service] }) as? BinderySynchronousDispatcher else {
            emit(EnvelopeWriter.status("res", id: call.id, status: "notImplemented"))
            return
        }
        do {
            switch try dispatcher.dispatchSynchronously(call) {
            case .empty:
                emit(EnvelopeWriter.ok(id: call.id, payload: nil))
            case .value(let payload):
                emit(EnvelopeWriter.ok(id: call.id, payload: payload))
            default:
                emit(EnvelopeWriter.status("res", id: call.id, status: "protocolError",
                                           error: EnvelopeError(code: "BND9008", message: "\(call.service).\(call.method): a synchronous method returns a value or nothing")))
            }
        } catch {
            emit(failure(error, call: call))
        }
    }

    private func run(_ call: BinderyCall, _ dispatcher: BinderyServiceDispatcher) async {
        do {
            switch try await dispatcher.dispatch(call) {
            case .empty:
                emit(EnvelopeWriter.ok(id: call.id, payload: nil))
            case .value(let payload):
                emit(EnvelopeWriter.ok(id: call.id, payload: payload))
#if canImport(UIKit)
            case .nativeView(let result):
                try Task.checkCancellation()
                // Swift owns this retain and releases it even if .NET drops a late response.
                // The managed peer acquires its own ownership before the callback returns.
                let reference = Unmanaged.passRetained(result.view)
                defer { reference.release() }
                emit(EnvelopeWriter.ok(id: call.id, payload: nil), view: reference.toOpaque())
#endif
            case .stream(let stream):
                lock.withLock { _ = streamingIds.insert(call.id) }
                for try await element in stream {
                    try Task.checkCancellation()
                    emit(EnvelopeWriter.event(id: call.id, payload: element))
                }
                try Task.checkCancellation()
                emit(EnvelopeWriter.status("end", id: call.id, status: "ok"))
                lock.withLock { _ = streamingIds.remove(call.id) }
            }
        } catch {
            emit(failure(error, call: call))
            lock.withLock { _ = streamingIds.remove(call.id) }
        }
    }

    private func failure(_ error: Error, call: BinderyCall) -> Data {
        // A stream that already started still terminates with "end"; requests with "res".
        let type = streamsStarted(call) ? "end" : "res"
        if error is CancellationError || Task.isCancelled {
            return EnvelopeWriter.status(type, id: call.id, status: "cancelled")
        }
        if let e = error as? BinderyError {
            switch e.kind {
            case .notImplemented:
                return EnvelopeWriter.status(type, id: call.id, status: "notImplemented")
            case .protocolError:
                return EnvelopeWriter.status(type, id: call.id, status: "protocolError",
                                             error: EnvelopeError(code: e.code, message: e.message, details: e.details))
            case .service:
                return EnvelopeWriter.status(type, id: call.id, status: "error",
                                             error: EnvelopeError(code: e.code, message: e.message, details: e.details))
            }
        }
        return EnvelopeWriter.status(type, id: call.id, status: "error",
                                     error: EnvelopeError(code: "unhandled", message: "\(error)",
                                                          details: ["type": String(reflecting: Swift.type(of: error))]))
    }

    private var streamingIds = Set<Int64>()
    private func streamsStarted(_ call: BinderyCall) -> Bool {
        lock.withLock { streamingIds.contains(call.id) }
    }

    private func cancelRequest(_ id: Int64) {
        let task = lock.withLock { running.removeValue(forKey: id) }
        task?.cancel()
    }

    // MARK: Outbound requests (native → .NET managed services)

    final class PendingCall: @unchecked Sendable {
        let continuation: CheckedContinuation<Data, Error>
        init(_ c: CheckedContinuation<Data, Error>) { continuation = c }
    }

    /// Calls a `[ManagedService]` implemented in .NET. Used by generated clients.
    /// Returns the whole response envelope; the generated client decodes its `p` with the expected type.
    public func invoke(service: String, method: String, arguments: Data) async throws -> Data {
        let id: Int64 = lock.withLock { nextId += 1; return nextId }
        return try await withTaskCancellationHandler {
            try await withCheckedThrowingContinuation { (c: CheckedContinuation<Data, Error>) in
                lock.withLock { pending[id] = PendingCall(c) }
                emit(EnvelopeWriter.request(id: id, service: service, method: method, payload: arguments))
            }
        } onCancel: { [self] in
            let p = lock.withLock { pending.removeValue(forKey: id) }
            if let p {
                emit(EnvelopeWriter.cancel(id: id))
                p.continuation.resume(throwing: CancellationError())
            }
        }
    }

    private func completePending(_ header: EnvelopeHeader, _ message: Data) {
        let p = lock.withLock { pending.removeValue(forKey: header.id) }
        guard let p else { return } // late response after cancellation
        switch header.s {
        case "ok":
            p.continuation.resume(returning: message)
        case "notImplemented":
            p.continuation.resume(throwing: BinderyError.notImplemented)
        case "cancelled":
            p.continuation.resume(throwing: CancellationError())
        case "error":
            let e = header.e
            p.continuation.resume(throwing: BinderyError(code: e?.code ?? "unhandled", message: e?.message ?? "", details: e?.details ?? [:]))
        default:
            let e = header.e
            p.continuation.resume(throwing: BinderyError(protocolCode: e?.code ?? "BND9003", message: e?.message ?? "protocol error"))
        }
    }
}
