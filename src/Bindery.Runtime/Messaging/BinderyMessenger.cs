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
    private readonly Dictionary<string, ManagedServiceDispatcher> _managed;
    private readonly ConcurrentDictionary<long, PendingCall> _pending = new();
    private readonly ConcurrentDictionary<long, CancellationTokenSource> _incoming = new();
    private long _nextId;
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
        _managed = new Dictionary<string, ManagedServiceDispatcher>(StringComparer.Ordinal);
        foreach (var d in managedServices)
            if (!_managed.TryAdd(d.ServiceId, d))
                throw new BinderyProtocolException(BinderyErrorCodes.DuplicateService, $"managed service '{d.ServiceId}' is registered twice");

        _transport.Start(OnMessage);
        foreach (var module in modules)
        {
            int rc = module.Register();
            if (rc == -1) throw new BinderyProtocolException(BinderyErrorCodes.AbiMismatch, $"module '{module.Name}' was generated for a different Bindery ABI version");
            if (rc == -2) throw new BinderyProtocolException(BinderyErrorCodes.DuplicateService, $"module '{module.Name}' registers a Service ID that is already registered");
            if (rc != 0) throw new BinderyProtocolException(BinderyErrorCodes.BridgeInitialization, $"module '{module.Name}' failed to register ({rc})");
            _logger.LogDebug("Bindery module {Module} registered", module.Name);
        }
        BinderyLifecycle.Attach(this);
    }

    // ---------------------------------------------------------------- outgoing requests

    public Task<T> InvokeAsync<T>(string service, string method, PayloadWriter? arguments, PayloadReader<T> result, CancellationToken cancellationToken)
    {
        var call = new PendingRequest<T>(service, method, result);
        Start(call, arguments, cancellationToken);
        return call.Task;
    }

    public Task InvokeAsync(string service, string method, PayloadWriter? arguments, CancellationToken cancellationToken)
    {
        var call = new PendingRequest<bool>(service, method, null);
        Start(call, arguments, cancellationToken);
        return call.Task;
    }

    public async IAsyncEnumerable<T> StreamAsync<T>(string service, string method, PayloadWriter? arguments, PayloadReader<T> item,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var call = new PendingStream<T>(service, method, item, _options.EventBufferCapacity, _logger);
        long id = Start(call, arguments, CancellationToken.None);
        try
        {
            await foreach (var value in call.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
                yield return value;
        }
        finally
        {
            // Early exit, cancellation or error on our side: tell the native producer to stop.
            if (_pending.TryRemove(id, out _) && !_disposed) Send(EnvelopeWriter.Cancel(id), id, "cancel");
        }
    }

    private long Start(PendingCall call, PayloadWriter? arguments, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ct.ThrowIfCancellationRequested();
        long id = Interlocked.Increment(ref _nextId);
        byte[] message = EnvelopeWriter.Request(id, call.Service, call.Method, arguments); // codec errors surface to the caller
        _pending[id] = call;
        if (ct.CanBeCanceled)
            call.CancellationRegistration = ct.Register(static s =>
            {
                var (self, id, token) = ((BinderyMessenger, long, CancellationToken))s!;
                self.CancelOutgoing(id, token);
            }, (this, id, ct));
        Send(message, id, "req");
        if (_disposed && _pending.TryRemove(id, out _)) call.Fail(new ObjectDisposedException(nameof(BinderyMessenger)));
        return id;
    }

    private void CancelOutgoing(long id, CancellationToken token)
    {
        if (!_pending.TryRemove(id, out var call)) return;
        call.Cancel(token);
        if (!_disposed) Send(EnvelopeWriter.Cancel(id), id, "cancel");
    }

    // ---------------------------------------------------------------- inbound

    private void OnMessage(byte[] message)
    {
        if (_disposed) return;
        EnvelopeHeader h;
        try { h = EnvelopeHeader.Parse(message); }
        catch (BinderyProtocolException ex)
        {
            _logger.LogError(ex, "Bindery: dropped malformed message");
            return;
        }
        Trace("←", h.Type, h.Id, h.Service, h.Method, message);

        switch (h.Type)
        {
            case MessageType.Response:
            case MessageType.End:
                if (_pending.TryRemove(h.Id, out var done)) done.Complete(ref h, message);
                break; // a late response after cancellation is dropped
            case MessageType.Event:
                if (_pending.TryGetValue(h.Id, out var stream)) stream.OnEvent(ref h, message);
                break;
            case MessageType.Request:
                var request = new IncomingRequest(h.Id, h.Service ?? "", h.Method ?? "", message, h.PayloadStart, h.PayloadLength);
                ThreadPool.UnsafeQueueUserWorkItem(static s => _ = s.self.DispatchIncomingAsync(s.request), (self: this, request), preferLocal: false);
                break;
            case MessageType.Cancel:
                if (_incoming.TryRemove(h.Id, out var cts)) cts.Cancel();
                break;
        }
    }

    private readonly record struct IncomingRequest(long Id, string Service, string Method, byte[] Message, int PayloadStart, int PayloadLength)
    {
        public ReadOnlyMemory<byte> Payload => PayloadLength > 0 ? Message.AsMemory(PayloadStart, PayloadLength) : "{}"u8.ToArray();
    }

    private async Task DispatchIncomingAsync(IncomingRequest req)
    {
        byte[] response;
        using var cts = new CancellationTokenSource();
        _incoming[req.Id] = cts;
        try
        {
            if (!_managed.TryGetValue(req.Service, out var dispatcher))
                throw new NativeMethodNotImplementedException(req.Service, req.Method);
            response = await dispatcher.DispatchAsync(req.Id, req.Method, req.Payload, cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            response = EnvelopeWriter.Status(req.Id, "cancelled");
        }
        catch (NativeMethodNotImplementedException)
        {
            response = EnvelopeWriter.Status(req.Id, "notImplemented");
        }
        catch (NativeServiceException ex)
        {
            response = EnvelopeWriter.Status(req.Id, "error", new ErrorInfo(ex.Code, ex.Message, ex.Details));
        }
        catch (BinderyProtocolException ex)
        {
            response = EnvelopeWriter.Status(req.Id, "protocolError", new ErrorInfo(ex.Code, ex.Message, new Dictionary<string, string>()));
        }
        catch (Exception ex)
        {
            // The stack trace stays on this side of the boundary (§4.3).
            _logger.LogError(ex, "Bindery: managed service {Service}.{Method} failed", req.Service, req.Method);
            response = EnvelopeWriter.Status(req.Id, "error", new ErrorInfo(NativeServiceException.UnhandledCode, ex.Message,
                new Dictionary<string, string> { ["type"] = ex.GetType().FullName ?? ex.GetType().Name }));
        }
        finally
        {
            _incoming.TryRemove(req.Id, out _);
        }
        if (!_disposed) Send(response, req.Id, "res");
    }

    // ---------------------------------------------------------------- plumbing

    private void Send(byte[] message, long id, string kind)
    {
        if (_logger.IsEnabled(LogLevel.Debug)) Trace("→", kind, id, message);
        _transport.Send(message);
    }

    private void Trace(string direction, MessageType type, long id, string? svc, string? m, byte[] message)
    {
        if (!_logger.IsEnabled(LogLevel.Debug)) return;
        if (_logger.IsEnabled(LogLevel.Trace))
            _logger.LogTrace("Bindery {Direction} {Type} {Id} {Service} {Method} {Payload}", direction, type, id, svc, m, Encoding.UTF8.GetString(message));
        else
            _logger.LogDebug("Bindery {Direction} {Type} {Id} {Service} {Method}", direction, type, id, svc, m);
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
        foreach (var id in _pending.Keys)
            if (_pending.TryRemove(id, out var call)) call.Fail(new ObjectDisposedException(nameof(BinderyMessenger)));
        foreach (var id in _incoming.Keys)
            if (_incoming.TryRemove(id, out var cts)) cts.Cancel();
    }

    internal int PendingCount => _pending.Count;

    // ---------------------------------------------------------------- pending calls

    private abstract class PendingCall(string service, string method)
    {
        public string Service { get; } = service;
        public string Method { get; } = method;
        public CancellationTokenRegistration CancellationRegistration { get; set; }

        public abstract void Complete(ref EnvelopeHeader h, byte[] message);
        public virtual void OnEvent(ref EnvelopeHeader h, byte[] message) { }
        public abstract void Fail(Exception error);
        public abstract void Cancel(CancellationToken token);

        protected Exception? ErrorFor(ref EnvelopeHeader h) => h.Status switch
        {
            ResponseStatus.Ok => null,
            ResponseStatus.Error => new NativeServiceException(h.Error?.Code ?? NativeServiceException.UnhandledCode, h.Error?.Message ?? "", h.Error?.Details),
            ResponseStatus.NotImplemented => new NativeMethodNotImplementedException(Service, Method),
            ResponseStatus.Cancelled => new OperationCanceledException($"{Service}.{Method} was cancelled by the native side"),
            _ => new BinderyProtocolException(h.Error?.Code ?? BinderyErrorCodes.MalformedMessage, h.Error?.Message ?? "protocol error"),
        };
    }

    private sealed class PendingRequest<T>(string service, string method, PayloadReader<T>? reader) : PendingCall(service, method)
    {
        private readonly TaskCompletionSource<T> _tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<T> Task => _tcs.Task;

        public override void Complete(ref EnvelopeHeader h, byte[] message)
        {
            CancellationRegistration.Dispose();
            if (ErrorFor(ref h) is { } error) { _tcs.TrySetException(error); return; }
            if (reader is null || !h.HasPayload) { _tcs.TrySetResult(default!); return; }
            try
            {
                var r = new Utf8JsonReader(h.Payload(message));
                BinderyJson.Next(ref r);
                _tcs.TrySetResult(reader(ref r));
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or BinderyProtocolException or FormatException)
            {
                _tcs.TrySetException(ex as BinderyProtocolException ?? BinderyJson.CodecError($"{Service}.{Method}: {ex.Message}", ex));
            }
        }

        public override void Fail(Exception error)
        {
            CancellationRegistration.Dispose();
            _tcs.TrySetException(error);
        }

        public override void Cancel(CancellationToken token) => _tcs.TrySetCanceled(token);
    }

    /// <summary>
    /// Events wait in a bounded channel; when the consumer falls behind the oldest is dropped (§4.3), and the
    /// first drop of each stream is logged as a warning.
    /// </summary>
    private sealed class PendingStream<T> : PendingCall
    {
        private readonly PayloadReader<T> reader;
        private readonly Channel<T> _channel;
        private int _dropped;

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
                if (Interlocked.Increment(ref _dropped) == 1)
                    logger.LogWarning("Bindery: stream {Service}.{Method} dropped events: the consumer is slower than the producer (EventBufferCapacity {Capacity})",
                        service, method, capacity);
            });
        }

        public int Dropped => Volatile.Read(ref _dropped);

        public ChannelReader<T> Reader => _channel.Reader;

        public override void OnEvent(ref EnvelopeHeader h, byte[] message)
        {
            try
            {
                var r = new Utf8JsonReader(h.Payload(message));
                BinderyJson.Next(ref r);
                _channel.Writer.TryWrite(reader(ref r));
            }
            catch (Exception ex)
            {
                _channel.Writer.TryComplete(ex as BinderyProtocolException ?? BinderyJson.CodecError($"{Service}.{Method}: {ex.Message}", ex));
            }
        }

        public override void Complete(ref EnvelopeHeader h, byte[] message) => _channel.Writer.TryComplete(ErrorFor(ref h));
        public override void Fail(Exception error) => _channel.Writer.TryComplete(error);
        public override void Cancel(CancellationToken token) => _channel.Writer.TryComplete(new OperationCanceledException(token));
    }
}
