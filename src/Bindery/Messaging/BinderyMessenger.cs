using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Bindery.Runtime;

/// <summary>
/// Sends and receives envelopes: correlation, cancellation, event streams and managed services.
/// Used only by generated code; not a public channel API (D19).
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class BinderyMessenger : IDisposable
{
    private readonly IBinderyTransport _transport;
    private readonly ILogger _logger;
    private readonly BinderyOptions _options;
    private readonly ConcurrentDictionary<string, ManagedServiceDispatcher> _managedDispatchers = new(StringComparer.Ordinal);
    private readonly HashSet<string> _moduleNames = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<long, PendingCall> _pendingCalls = new();
    private readonly ConcurrentDictionary<long, CancellationTokenSource> _incomingCancellations = new();
    private long _nextRequestId;
    private volatile bool _disposed;

    internal BinderyMessenger(
        IBinderyTransport transport,
        IEnumerable<IBinderyModule> modules,
        IEnumerable<ManagedServiceDispatcher> managedServices,
        BinderyOptions options,
        ILogger? logger)
    {
        _transport = transport;
        _options = options;
        _logger = logger ?? NullLogger.Instance;
        AddManagedServices(managedServices);
        _transport.Start(OnMessage);
        try { AddModules(modules); }
        catch { _transport.Stop(); throw; }
        BinderyLifecycle.Attach(this);
    }

    /// <summary>Adds modules and managed services after construction. A module already registered is skipped.</summary>
    internal void Attach(IEnumerable<IBinderyModule> modules, IEnumerable<ManagedServiceDispatcher> managedServices)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        AddManagedServices(managedServices);
        AddModules(modules);
    }

    private void AddManagedServices(IEnumerable<ManagedServiceDispatcher> managedServices)
    {
        foreach (var dispatcher in managedServices)
            if (!_managedDispatchers.TryAdd(dispatcher.ServiceId, dispatcher))
                throw new BinderyProtocolException(BinderyErrorCodes.DuplicateService, $"managed service '{dispatcher.ServiceId}' is registered twice");
    }

    private void AddModules(IEnumerable<IBinderyModule> modules)
    {
        lock (_moduleNames)
            foreach (var module in modules)
            {
                if (_moduleNames.Contains(module.Name)) continue;
                int registrationStatus = module.Register();
                if (registrationStatus == -1) throw new BinderyProtocolException(BinderyErrorCodes.AbiMismatch, $"module '{module.Name}' was generated for a different Bindery ABI version");
                if (registrationStatus == -2) throw new BinderyProtocolException(BinderyErrorCodes.DuplicateService, $"module '{module.Name}' registers a Service ID that is already registered");
                if (registrationStatus != 0) throw new BinderyProtocolException(BinderyErrorCodes.BridgeInitialization, $"module '{module.Name}' failed to register ({registrationStatus})");
                _moduleNames.Add(module.Name);
                _logger.LogDebug("Bindery module {Module} registered", module.Name);
            }
    }

    // ---------------------------------------------------------------- outgoing requests

    public Task<T> InvokeAsync<T>(string serviceId, string methodId, PayloadWriter? writeArguments, PayloadReader<T> readResult, CancellationToken cancellationToken)
    {
        var call = new PendingRequest<T>(serviceId, methodId, readResult);
        SendRequest(call, writeArguments, cancellationToken);
        return call.Task;
    }

    public Task<NativeView> InvokeNativeViewAsync(string serviceId, string methodId, PayloadWriter? writeArguments, CancellationToken cancellationToken)
    {
        var call = new PendingRequest<NativeView>(serviceId, methodId, null, static view =>
            view?.Invoke() ?? throw BinderyJson.CodecError("Missing native view in response."));
        SendRequest(call, writeArguments, cancellationToken);
        return call.Task;
    }

    public Task InvokeAsync(string serviceId, string methodId, PayloadWriter? writeArguments, CancellationToken cancellationToken)
    {
        var call = new PendingRequest<bool>(serviceId, methodId, null);
        SendRequest(call, writeArguments, cancellationToken);
        return call.Task;
    }

    // ---------------------------------------------------------------- synchronous calls

    /// <summary>Runs a synchronous contract method: the native handler executes before this returns.</summary>
    public T Invoke<T>(string serviceId, string methodId, PayloadWriter? writeArguments, PayloadReader<T> readResult) =>
        CallInline(new PendingRequest<T>(serviceId, methodId, readResult), writeArguments);

    /// <inheritdoc cref="Invoke{T}"/>
    public void Invoke(string serviceId, string methodId, PayloadWriter? writeArguments) =>
        CallInline(new PendingRequest<bool>(serviceId, methodId, null), writeArguments);

    /// <summary>
    /// The native core runs the handler on this thread (or, for <c>[MainThread]</c>, waits for the main thread)
    /// and delivers the response from inside <c>Send</c>: nothing here waits on another .NET thread.
    /// </summary>
    private T CallInline<T>(PendingRequest<T> call, PayloadWriter? arguments)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        long id = Interlocked.Increment(ref _nextRequestId);
        byte[] message = EnvelopeWriter.Call(id, call.Service, call.Method, arguments);
        _pendingCalls[id] = call;
        try { Send(message, id, "call"); }
        finally { _pendingCalls.TryRemove(id, out _); }
        if (!call.Task.IsCompleted)
            throw new BinderyProtocolException(BinderyErrorCodes.SynchronousCallNotCompleted,
                $"{call.Service}.{call.Method}: the native core returned without a response. Is the BinderyCore in the app older than Bindery?");
        return call.Task.GetAwaiter().GetResult();
    }

    public async IAsyncEnumerable<T> StreamAsync<T>(string serviceId, string methodId, PayloadWriter? writeArguments, PayloadReader<T> readEvent,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var call = new PendingStream<T>(serviceId, methodId, readEvent, _options.EventBufferCapacity, _logger);
        long id = SendRequest(call, writeArguments, CancellationToken.None);
        try
        {
            await foreach (var value in call.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
                yield return value;
        }
        finally
        {
            // Early exit, cancellation or error on our side: tell the native producer to stop.
            if (_pendingCalls.TryRemove(id, out _) && !_disposed) Send(EnvelopeWriter.Cancel(id), id, "cancel");
        }
    }

    private long SendRequest(PendingCall call, PayloadWriter? arguments, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        long id = Interlocked.Increment(ref _nextRequestId);
        byte[] message = EnvelopeWriter.Request(id, call.Service, call.Method, arguments); // codec errors surface to the caller
        _pendingCalls[id] = call;
        if (cancellationToken.CanBeCanceled)
            call.CancellationRegistration = cancellationToken.Register(static s =>
            {
                var (self, id, token) = ((BinderyMessenger, long, CancellationToken))s!;
                self.CancelOutgoing(id, token);
            }, (this, id, cancellationToken));
        Send(message, id, "req");
        if (_disposed && _pendingCalls.TryRemove(id, out _)) call.Fail(new ObjectDisposedException(nameof(BinderyMessenger)));
        return id;
    }

    private void CancelOutgoing(long id, CancellationToken token)
    {
        if (!_pendingCalls.TryRemove(id, out var call)) return;
        call.Cancel(token);
        if (!_disposed) Send(EnvelopeWriter.Cancel(id), id, "cancel");
    }

    // ---------------------------------------------------------------- inbound

    private void OnMessage(byte[] message, Func<NativeView>? view)
    {
        if (_disposed) return;
        EnvelopeHeader header;
        try { header = EnvelopeHeader.Parse(message); }
        catch (BinderyProtocolException ex)
        {
            _logger.LogError(ex, "Bindery: dropped malformed message");
            return;
        }
        Trace("←", header.Type, header.Id, header.Service, header.Method, message);

        switch (header.Type)
        {
            case MessageType.Response:
            case MessageType.End:
                if (_pendingCalls.TryRemove(header.Id, out var completedCall)) completedCall.Complete(ref header, message, view);
                break; // a late response after cancellation is dropped
            case MessageType.Event:
                if (_pendingCalls.TryGetValue(header.Id, out var stream)) stream.OnEvent(ref header, message);
                break;
            case MessageType.Request:
                var request = new IncomingRequest(header.Id, header.Service ?? "", header.Method ?? "", message, header.PayloadOffsetBytes, header.PayloadLengthBytes);
                ThreadPool.UnsafeQueueUserWorkItem(static s => _ = s.self.DispatchIncomingRequestAndReplyAsync(s.request), (self: this, request), preferLocal: false);
                break;
            case MessageType.Cancel:
                if (_incomingCancellations.TryRemove(header.Id, out var requestCancellation)) requestCancellation.Cancel();
                break;
        }
    }

    private readonly record struct IncomingRequest(long Id, string Service, string Method, byte[] Message, int PayloadOffsetBytes, int PayloadLengthBytes)
    {
        public ReadOnlyMemory<byte> Payload => PayloadLengthBytes > 0 ? Message.AsMemory(PayloadOffsetBytes, PayloadLengthBytes) : "{}"u8.ToArray();
    }

    private async Task DispatchIncomingRequestAndReplyAsync(IncomingRequest request)
    {
        byte[] response;
        using var requestCancellation = new CancellationTokenSource();
        _incomingCancellations[request.Id] = requestCancellation;
        try
        {
            if (!_managedDispatchers.TryGetValue(request.Service, out var dispatcher))
                throw new NativeMethodNotImplementedException(request.Service, request.Method);
            response = await dispatcher.DispatchAsync(request.Id, request.Method, request.Payload, requestCancellation.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (requestCancellation.IsCancellationRequested)
        {
            response = EnvelopeWriter.Status(request.Id, "cancelled");
        }
        catch (NativeMethodNotImplementedException)
        {
            response = EnvelopeWriter.Status(request.Id, "notImplemented");
        }
        catch (NativeServiceException ex)
        {
            response = EnvelopeWriter.Status(request.Id, "error", new ErrorInfo(ex.Code, ex.Message, ex.Details));
        }
        catch (BinderyProtocolException ex)
        {
            response = EnvelopeWriter.Status(request.Id, "protocolError", new ErrorInfo(ex.Code, ex.Message, new Dictionary<string, string>()));
        }
        catch (Exception ex)
        {
            // The stack trace stays on this side of the boundary (§4.3).
            _logger.LogError(ex, "Bindery: managed service {Service}.{Method} failed", request.Service, request.Method);
            response = EnvelopeWriter.Status(request.Id, "error", new ErrorInfo(NativeServiceException.UnhandledCode, ex.Message,
                new Dictionary<string, string> { ["type"] = ex.GetType().FullName ?? ex.GetType().Name }));
        }
        finally
        {
            _incomingCancellations.TryRemove(request.Id, out _);
        }
        if (!_disposed) Send(response, request.Id, "res");
    }

    // ---------------------------------------------------------------- plumbing

    private void Send(byte[] message, long id, string kind)
    {
        if (_logger.IsEnabled(LogLevel.Debug)) Trace("→", kind, id, message);
        _transport.Send(message);
    }

    private void Trace(string direction, MessageType type, long id, string? service, string? method, byte[] message)
    {
        if (!_logger.IsEnabled(LogLevel.Debug)) return;
        if (_logger.IsEnabled(LogLevel.Trace))
            _logger.LogTrace("Bindery {Direction} {Type} {Id} {Service} {Method} {Payload}", direction, type, id, service, method, Encoding.UTF8.GetString(message));
        else
            _logger.LogDebug("Bindery {Direction} {Type} {Id} {Service} {Method}", direction, type, id, service, method);
    }

    private void Trace(string direction, string kind, long id, byte[] message)
    {
        if (_logger.IsEnabled(LogLevel.Trace))
            _logger.LogTrace("Bindery {Direction} {Type} {Id} {Payload}", direction, kind, id, Encoding.UTF8.GetString(message));
        else
            _logger.LogDebug("Bindery {Direction} {Type} {Id}", direction, kind, id);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        BinderyLifecycle.Detach(this);
        _transport.Stop();
        foreach (var id in _pendingCalls.Keys)
            if (_pendingCalls.TryRemove(id, out var call)) call.Fail(new ObjectDisposedException(nameof(BinderyMessenger)));
        foreach (var id in _incomingCancellations.Keys)
            if (_incomingCancellations.TryRemove(id, out var requestCancellation)) requestCancellation.Cancel();
    }

    internal int PendingCount => _pendingCalls.Count;

    // ---------------------------------------------------------------- pending calls

    private abstract class PendingCall(string service, string method)
    {
        public string Service { get; } = service;
        public string Method { get; } = method;
        public CancellationTokenRegistration CancellationRegistration { get; set; }

        public abstract void Complete(ref EnvelopeHeader header, byte[] message, Func<NativeView>? view);
        public virtual void OnEvent(ref EnvelopeHeader header, byte[] message) { }
        public abstract void Fail(Exception error);
        public abstract void Cancel(CancellationToken token);

        protected Exception? GetResponseException(ref EnvelopeHeader header) => header.Status switch
        {
            ResponseStatus.Ok => null,
            ResponseStatus.Error => new NativeServiceException(header.Error?.Code ?? NativeServiceException.UnhandledCode, header.Error?.Message ?? "", header.Error?.Details),
            ResponseStatus.NotImplemented => new NativeMethodNotImplementedException(Service, Method),
            ResponseStatus.Cancelled => new OperationCanceledException($"{Service}.{Method} was cancelled by the native side"),
            _ => new BinderyProtocolException(header.Error?.Code ?? BinderyErrorCodes.MalformedMessage, header.Error?.Message ?? "protocol error"),
        };
    }

    private sealed class PendingRequest<T>(string service, string method, PayloadReader<T>? reader, Func<Func<NativeView>?, T>? readView = null) : PendingCall(service, method)
    {
        private readonly TaskCompletionSource<T> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<T> Task => _completion.Task;

        public override void Complete(ref EnvelopeHeader header, byte[] message, Func<NativeView>? view)
        {
            CancellationRegistration.Dispose();
            if (GetResponseException(ref header) is { } error) { _completion.TrySetException(error); return; }
            if (readView is not null)
            {
                try { _completion.TrySetResult(readView(view)); }
                catch (Exception ex) { _completion.TrySetException(ex); }
                return;
            }
            if (reader is null || !header.HasPayload) { _completion.TrySetResult(default!); return; }
            try
            {
                var jsonReader = new Utf8JsonReader(header.Payload(message));
                BinderyJson.Next(ref jsonReader);
                _completion.TrySetResult(reader(ref jsonReader));
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or BinderyProtocolException or FormatException)
            {
                _completion.TrySetException(ex as BinderyProtocolException ?? BinderyJson.CodecError($"{Service}.{Method}: {ex.Message}", ex));
            }
        }

        public override void Fail(Exception error)
        {
            CancellationRegistration.Dispose();
            _completion.TrySetException(error);
        }

        public override void Cancel(CancellationToken token) => _completion.TrySetCanceled(token);
    }

    /// <summary>
    /// Events wait in a bounded channel; when the consumer falls behind the oldest is dropped (§4.3), and the
    /// first drop of each stream is logged as a warning.
    /// </summary>
    private sealed class PendingStream<T> : PendingCall
    {
        private readonly PayloadReader<T> reader;
        private readonly Channel<T> _channel;
        private int _droppedEventCount;

        public PendingStream(string service, string method, PayloadReader<T> reader, int capacity, ILogger logger) : base(service, method)
        {
            this.reader = reader;
            _channel = Channel.CreateBounded<T>(new BoundedChannelOptions(Math.Max(1, capacity))
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false,
            }, _ =>
            {
                if (Interlocked.Increment(ref _droppedEventCount) == 1)
                    logger.LogWarning("Bindery: stream {Service}.{Method} dropped events: the consumer is slower than the producer (EventBufferCapacity {Capacity})",
                        service, method, capacity);
            });
        }

        public int Dropped => Volatile.Read(ref _droppedEventCount);

        public ChannelReader<T> Reader => _channel.Reader;

        public override void OnEvent(ref EnvelopeHeader header, byte[] message)
        {
            try
            {
                var jsonReader = new Utf8JsonReader(header.Payload(message));
                BinderyJson.Next(ref jsonReader);
                _channel.Writer.TryWrite(reader(ref jsonReader));
            }
            catch (Exception ex)
            {
                _channel.Writer.TryComplete(ex as BinderyProtocolException ?? BinderyJson.CodecError($"{Service}.{Method}: {ex.Message}", ex));
            }
        }

        public override void Complete(ref EnvelopeHeader header, byte[] message, Func<NativeView>? view) => _channel.Writer.TryComplete(GetResponseException(ref header));
        public override void Fail(Exception error) => _channel.Writer.TryComplete(error);
        public override void Cancel(CancellationToken token) => _channel.Writer.TryComplete(new OperationCanceledException(token));
    }
}
