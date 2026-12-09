using System.Text.Json;
using Bindery.Runtime;

namespace Bindery;

/// <summary>
/// Forwards host lifecycle events to the native handlers that adopt <c>BinderyLifecycleObserver</c> (§4.5):
/// one line per hook in the app, through UseBinderyLifecycle in MAUI. Events forwarded before the Bindery messenger
/// exists (a URL at cold launch, for example) are kept and delivered once it is created.
/// </summary>
public static partial class BinderyLifecycle
{
    internal const string ServiceId = "bindery/lifecycle";
    internal const int BufferCapacity = 32;

    private static readonly object s_gate = new();
    private static readonly Queue<Func<BinderyMessenger, Task>> s_buffer = new();
    private static BinderyMessenger? s_messenger;

    /// <summary>Delivers a URL. The result is true if a native handler handled it.</summary>
    public static Task<bool> OpenUrlAsync(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        string text = url.OriginalString;
        return Forward(m => m.InvokeAsync(ServiceId, "openUrl", w =>
        {
            w.WriteStartObject();
            w.WriteString("url", text);
            w.WriteEndObject();
        }, BinderyJson.ReadBoolean, CancellationToken.None));
    }

    /// <summary>Delivers the APNs device token.</summary>
    public static Task RegisteredForRemoteNotificationsAsync(ReadOnlyMemory<byte> deviceToken)
    {
        byte[] token = deviceToken.ToArray();
        return Forward(async m =>
        {
            await m.InvokeAsync(ServiceId, "pushToken", w =>
            {
                w.WriteStartObject();
                w.WriteBase64String("token", token);
                w.WriteEndObject();
            }, CancellationToken.None).ConfigureAwait(false);
            return true;
        });
    }

    /// <summary>Delivers a failed push registration.</summary>
    public static Task FailedToRegisterForRemoteNotificationsAsync(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return Forward(async m =>
        {
            await m.InvokeAsync(ServiceId, "pushTokenError", w =>
            {
                w.WriteStartObject();
                w.WriteString("message", message);
                w.WriteEndObject();
            }, CancellationToken.None).ConfigureAwait(false);
            return true;
        });
    }

    /// <summary>Delivers a remote notification; <paramref name="userInfoJson"/> is its payload as a JSON object.</summary>
    public static Task ReceivedRemoteNotificationAsync(string userInfoJson)
    {
        ArgumentNullException.ThrowIfNull(userInfoJson);
        using (var doc = JsonDocument.Parse(userInfoJson))
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                throw new ArgumentException("the notification payload must be a JSON object", nameof(userInfoJson));
        return Forward(async m =>
        {
            await m.InvokeAsync(ServiceId, "remoteNotification", w =>
            {
                w.WriteStartObject();
                w.WritePropertyName("userInfo");
                w.WriteRawValue(userInfoJson, skipInputValidation: true);
                w.WriteEndObject();
            }, CancellationToken.None).ConfigureAwait(false);
            return true;
        });
    }

    private static Task<bool> Forward(Func<BinderyMessenger, Task<bool>> send)
    {
        BinderyMessenger? messenger;
        lock (s_gate)
        {
            messenger = s_messenger;
            if (messenger is null)
            {
                var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                if (s_buffer.Count == BufferCapacity) s_buffer.Dequeue(); // keep the most recent events
                s_buffer.Enqueue(async m =>
                {
                    try { tcs.TrySetResult(await send(m).ConfigureAwait(false)); }
                    catch (Exception ex) { tcs.TrySetException(ex); }
                });
                return tcs.Task;
            }
        }
        return send(messenger);
    }

    /// <summary>Called by the messenger once its modules are registered.</summary>
    internal static void Attach(BinderyMessenger messenger)
    {
        Func<BinderyMessenger, Task>[] buffered;
        lock (s_gate)
        {
            s_messenger = messenger;
            buffered = [.. s_buffer];
            s_buffer.Clear();
        }
        foreach (var send in buffered) _ = send(messenger);
    }

    internal static void Detach(BinderyMessenger messenger)
    {
        lock (s_gate)
            if (ReferenceEquals(s_messenger, messenger)) s_messenger = null;
    }

    internal static int BufferedCount
    {
        get { lock (s_gate) return s_buffer.Count; }
    }
}
