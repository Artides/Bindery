// M0 spike — throwaway code. The fixed interop surface (D1, D2).
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Bindery.Spike;

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct BndHost
{
    public int AbiVersion;
    public delegate* unmanaged<byte*, int, void> OnMessage;
}

internal static unsafe partial class Native
{
    // Dynamic frameworks are resolved by name through the app's @rpath (assumption 1).
    private const string Core = "@rpath/BinderyCore.framework/BinderyCore";
    private const string Module = "@rpath/SpikeModule.framework/SpikeModule";

    [LibraryImport(Core)]
    public static partial int bnd_initialize(BndHost* host);

    [LibraryImport(Core)]
    public static partial void bnd_send(byte* data, int length);

    [LibraryImport(Module)]
    public static partial int bnd_register_spike();
}

/// <summary>Minimal transport: bytes in, bytes out, never blocks.</summary>
public static unsafe class Transport
{
    public const int AbiVersion = 1;
    private static Action<byte[], bool>? s_receiver;

    public static void Initialize(Action<byte[], bool> receiver)
    {
        s_receiver = receiver;
        var host = new BndHost { AbiVersion = AbiVersion, OnMessage = &OnMessage };
        int rc = Native.bnd_initialize(&host);
        if (rc != 0) throw new InvalidOperationException($"bnd_initialize failed: {rc}");
        rc = Native.bnd_register_spike();
        if (rc != 0) throw new InvalidOperationException($"bnd_register_spike failed: {rc}");
    }

    public static void Send(ReadOnlySpan<byte> message)
    {
        fixed (byte* p = message) Native.bnd_send(p, message.Length);
    }

    [UnmanagedCallersOnly]
    private static void OnMessage(byte* data, int length)
    {
        // The callee copies before returning (buffer ownership rule §3.1).
        var copy = new ReadOnlySpan<byte>(data, length).ToArray();
        bool onMain = Foundation.NSThread.IsMain;
        try { s_receiver?.Invoke(copy, onMain); }
        catch (Exception ex) { Console.Error.WriteLine($"BINDERY_M0 receiver threw: {ex}"); }
    }
}
