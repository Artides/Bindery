using System.ComponentModel;
using System.Text.Json;

namespace Bindery.Runtime;

/// <summary>
/// Bytes in, bytes out. <see cref="Send"/> returns at once, except for a <c>call</c> message: the native core
/// runs that handler on the calling thread and delivers its response before returning (§3.1).
/// One implementation per platform.
/// </summary>
internal interface IBinderyTransport
{
    /// <summary>
    /// Starts delivering inbound messages on any thread. Throws <see cref="InvalidOperationException"/> when
    /// another receiver is live: the native core is one per process. The optional view factory must be used
    /// synchronously during the callback, while the native reference is valid.
    /// </summary>
    void Start(Action<byte[], Func<NativeView>?> receiver);

    void Send(ReadOnlySpan<byte> message);

    /// <summary>Stops delivering messages to the receiver. The native core lives as long as the process.</summary>
    void Stop();
}

/// <summary>A native module of an integration package; generated.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IBinderyModule
{
    string Name { get; }

    /// <summary>Calls <c>bnd_register_&lt;module&gt;</c>: 0 ok, -1 ABI mismatch, -2 duplicate Service ID.</summary>
    int Register();
}

/// <summary>Dispatches requests from native code to a <c>[ManagedService]</c>; generated.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class ManagedServiceDispatcher
{
    public abstract string ServiceId { get; }

    /// <summary>Handles one request and returns the encoded response envelope.</summary>
    public abstract ValueTask<byte[]> DispatchAsync(long id, string method, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken);

    protected static byte[] Ok(long id, PayloadWriter? result = null) => EnvelopeWriter.Ok(id, result);

    protected Exception NotImplemented(string method) => new NativeMethodNotImplementedException(ServiceId, method);

    /// <summary>A reader positioned on the first token of the payload object.</summary>
    protected static Utf8JsonReader OpenPayload(ReadOnlyMemory<byte> payload)
    {
        var reader = new Utf8JsonReader(payload.Span);
        BinderyJson.Next(ref reader);
        return reader;
    }
}

/// <summary>Global options of the Bindery runtime.</summary>
public sealed class BinderyOptions
{
    /// <summary>Capacity of the per-stream event buffer; when full, the oldest event is dropped.</summary>
    public int EventBufferCapacity { get; set; } = 64;
}
