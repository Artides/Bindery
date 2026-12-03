// M0 spike — throwaway code. Hand-written JNI with Java.Interop primitives (D4) + RegisterNatives (D5).
using System.Runtime.InteropServices;
using Java.Interop;

namespace Bindery.Spike;

public static unsafe class Transport
{
    public const int AbiVersion = 1;
    private static JniObjectReference s_class;      // global ref to dev/bindery/core/BinderyCore
    private static JniMethodInfo? s_send;
    private static Action<byte[]>? s_receiver;

    public static void Initialize(Android.Content.Context context, Action<byte[]> receiver)
    {
        s_receiver = receiver;
        var local = JniEnvironment.Types.FindClass("dev/bindery/core/BinderyCore");
        s_class = local.NewGlobalRef();
        JniObjectReference.Dispose(ref local);

        ReadOnlySpan<byte> name = "onMessage\0"u8, sig = "([B)V\0"u8;
        fixed (byte* n = name) fixed (byte* s = sig)
        {
            delegate* unmanaged<IntPtr, IntPtr, IntPtr, void> fn = &OnMessage;
            JniEnvironment.Types.RegisterNatives(s_class, [new JniNativeMethod(n, s, (IntPtr)fn)]);
        }

        var init = JniEnvironment.StaticMethods.GetStaticMethodID(s_class, "initialize", "(Landroid/content/Context;I)V");
        var args = stackalloc JniArgumentValue[2];
        args[0] = new JniArgumentValue(context.PeerReference);
        args[1] = new JniArgumentValue(AbiVersion);
        JniEnvironment.StaticMethods.CallStaticVoidMethod(s_class, init, args);

        s_send = JniEnvironment.StaticMethods.GetStaticMethodID(s_class, "send", "([B)V");

        var module = JniEnvironment.Types.FindClass("dev/bindery/core/SpikeModule");
        var reg = JniEnvironment.StaticMethods.GetStaticMethodID(module, "register", "()V");
        JniEnvironment.StaticMethods.CallStaticVoidMethod(module, reg);
        JniObjectReference.Dispose(ref module);
    }

    public static void Send(ReadOnlySpan<byte> message)
    {
        var array = JniEnvironment.Arrays.NewByteArray(message.Length);
        try
        {
            fixed (byte* p = message) JniEnvironment.Arrays.SetByteArrayRegion(array, 0, message.Length, (sbyte*)p);
            var arg = new JniArgumentValue(array);
            JniEnvironment.StaticMethods.CallStaticVoidMethod(s_class, s_send!, &arg);
        }
        finally { JniObjectReference.Dispose(ref array); }
    }

    [UnmanagedCallersOnly]
    private static void OnMessage(IntPtr jnienv, IntPtr klass, IntPtr jarray)
    {
        if (!JniEnvironment.BeginMarshalMethod(jnienv, out var envp, out var runtime)) return;
        try
        {
            var array = new JniObjectReference(jarray);
            int len = JniEnvironment.Arrays.GetArrayLength(array);
            var copy = new byte[len];
            fixed (byte* p = copy) JniEnvironment.Arrays.GetByteArrayRegion(array, 0, len, (sbyte*)p);
            s_receiver?.Invoke(copy);
        }
        catch (Exception ex) { envp.SetPendingException(ex); }
        finally { JniEnvironment.EndMarshalMethod(ref envp); }
    }
}
