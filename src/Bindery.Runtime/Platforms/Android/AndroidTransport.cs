using System.Runtime.InteropServices;
using Bindery.Runtime;
using Java.Interop;

namespace Bindery.Platforms;

/// <summary>
/// The fixed Android surface (D4, D5): hand-written JNI calls to <c>dev.bindery.core.BinderyCore.initialize</c>
/// and <c>send</c>, and one <c>external onMessage</c> bound to an <c>[UnmanagedCallersOnly]</c> method with
/// <c>RegisterNatives</c>. No Java Callable Wrappers, no binding.
/// </summary>
internal sealed unsafe class AndroidTransport : IBinderyTransport
{
    /// <summary>ABI of the bridge and of generated modules. Bumped on incompatible changes.</summary>
    public const int AbiVersion = 1;

    internal const string CoreClass = "dev/bindery/core/BinderyCore";

    private static readonly object s_gate = new();
    private static bool s_initialized;
    private static JniObjectReference s_class;   // global reference to BinderyCore
    private static JniMethodInfo? s_send;
    private static volatile Action<byte[]>? s_receiver;

    public void Start(Action<byte[]> receiver)
    {
        lock (s_gate)
        {
            s_receiver = receiver;
            if (s_initialized) return;
            var local = JniEnvironment.Types.FindClass(CoreClass);
            s_class = local.NewGlobalRef();
            JniObjectReference.Dispose(ref local);

            ReadOnlySpan<byte> name = "onMessage\0"u8, signature = "([B)V\0"u8;
            fixed (byte* n = name)
            fixed (byte* s = signature)
            {
                delegate* unmanaged<IntPtr, IntPtr, IntPtr, void> callback = &OnMessage;
                JniEnvironment.Types.RegisterNatives(s_class, [new JniNativeMethod(n, s, (IntPtr)callback)]);
            }

            var initialize = JniEnvironment.StaticMethods.GetStaticMethodID(s_class, "initialize", "(Landroid/content/Context;I)I");
            var args = stackalloc JniArgumentValue[2];
            args[0] = new JniArgumentValue(Android.App.Application.Context.PeerReference);
            args[1] = new JniArgumentValue(AbiVersion);
            int rc = JniEnvironment.StaticMethods.CallStaticIntMethod(s_class, initialize, args);
            if (rc != 0)
                throw new BinderyProtocolException(rc == -1 ? BinderyErrorCodes.AbiMismatch : BinderyErrorCodes.BridgeInitialization,
                    $"BinderyCore.initialize failed ({rc})");

            s_send = JniEnvironment.StaticMethods.GetStaticMethodID(s_class, "send", "([B)V");
            s_initialized = true;
        }
    }

    public void Send(ReadOnlySpan<byte> message)
    {
        var array = JniEnvironment.Arrays.NewByteArray(message.Length);
        try
        {
            fixed (byte* p = message) JniEnvironment.Arrays.SetByteArrayRegion(array, 0, message.Length, (sbyte*)p);
            var arg = new JniArgumentValue(array);
            JniEnvironment.StaticMethods.CallStaticVoidMethod(s_class, s_send!, &arg);
        }
        finally
        {
            JniObjectReference.Dispose(ref array);
        }
    }

    public void Stop() => s_receiver = null;

    [UnmanagedCallersOnly]
    private static void OnMessage(IntPtr jnienv, IntPtr klass, IntPtr jarray)
    {
        if (!JniEnvironment.BeginMarshalMethod(jnienv, out var envp, out _)) return;
        try
        {
            // The callee copies before returning (§3.1); managed work leaves the Java thread at once.
            var array = new JniObjectReference(jarray);
            int length = JniEnvironment.Arrays.GetArrayLength(array);
            var copy = new byte[length];
            fixed (byte* p = copy) JniEnvironment.Arrays.GetByteArrayRegion(array, 0, length, (sbyte*)p);
            s_receiver?.Invoke(copy);
        }
        catch (Exception ex)
        {
            // Never let a managed exception unwind into Java.
            Console.Error.WriteLine($"Bindery: inbound message handler failed: {ex}");
        }
        finally
        {
            JniEnvironment.EndMarshalMethod(ref envp);
        }
    }
}

/// <summary>Registers generated Kotlin modules; called by the generated <c>IBinderyModule</c>.</summary>
[System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
public static class AndroidModules
{
    /// <summary>Calls the static <c>register()</c> of a generated registration class (JNI name). 0 ok, -1 ABI mismatch, -2 duplicate Service ID.</summary>
    public static int Register(string registrationClass)
    {
        ArgumentException.ThrowIfNullOrEmpty(registrationClass);
        JniObjectReference type;
        try { type = JniEnvironment.Types.FindClass(registrationClass); }
        catch (Exception ex)
        {
            throw new BinderyProtocolException(BinderyErrorCodes.BridgeInitialization,
                $"the Kotlin module class {registrationClass} was not found: is the module AAR in the app, and kept by R8?", ex);
        }
        try
        {
            var register = JniEnvironment.StaticMethods.GetStaticMethodID(type, "register", "()I");
            return JniEnvironment.StaticMethods.CallStaticIntMethod(type, register);
        }
        finally
        {
            JniObjectReference.Dispose(ref type);
        }
    }
}
