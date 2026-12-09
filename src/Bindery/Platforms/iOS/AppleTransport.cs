using System.Runtime.InteropServices;
using Bindery.Runtime;

namespace Bindery.Platforms;

/// <summary>The fixed iOS surface (D1, D2): <c>bnd_initialize</c>, <c>bnd_send</c> and one callback.</summary>
internal sealed unsafe partial class AppleTransport : IBinderyTransport
{
    /// <summary>ABI of the C surface and of generated modules. Bumped on incompatible changes.</summary>
    public const int AbiVersion = 1;

    private const string Core = "@rpath/BinderyCore.framework/BinderyCore";

    [StructLayout(LayoutKind.Sequential)]
    private struct BndHost
    {
        public int AbiVersion;
        public delegate* unmanaged<byte*, int, nint, void> OnMessage;
    }

    [LibraryImport(Core)]
    private static partial int bnd_initialize(BndHost* host);

    [LibraryImport(Core)]
    private static partial void bnd_send(byte* data, int lengthBytes);

    private static readonly object s_gate = new();
    private static bool s_initialized;
    private static volatile Action<byte[], Func<NativeView>?>? s_receiver;

    public void Start(Action<byte[], Func<NativeView>?> receiver)
    {
        lock (s_gate)
        {
            if (s_receiver is not null)
                throw new InvalidOperationException("Bindery is already running in this process. Register the existing BinderyHost with services.AddBindery(host) instead of starting another bridge.");
            if (s_initialized) { s_receiver = receiver; return; }
            var host = new BndHost { AbiVersion = AbiVersion, OnMessage = &OnMessage };
            int rc = bnd_initialize(&host);
            if (rc != 0)
                throw new BinderyProtocolException(rc == -1 ? BinderyErrorCodes.AbiMismatch : BinderyErrorCodes.BridgeInitialization,
                    $"bnd_initialize failed ({rc})");
            s_initialized = true;
            s_receiver = receiver;
        }
    }

    public void Send(ReadOnlySpan<byte> message)
    {
        fixed (byte* p = message) bnd_send(p, message.Length);
    }

    public void Stop() => s_receiver = null;

    [UnmanagedCallersOnly]
    private static void OnMessage(byte* data, int lengthBytes, nint view)
    {
        // The callee copies before returning (§3.1); managed work leaves the native thread at once.
        var copy = new ReadOnlySpan<byte>(data, lengthBytes).ToArray();
        try { s_receiver?.Invoke(copy, view == 0 ? null : () =>
            new NativeView(ObjCRuntime.Runtime.GetNSObject((ObjCRuntime.NativeHandle)view, owns: false) as UIKit.UIView
                ?? throw BinderyJson.CodecError("Invalid UIView in response."))); }
        catch (Exception ex) { Console.Error.WriteLine($"Bindery: inbound message handler failed: {ex}"); }
    }
}
