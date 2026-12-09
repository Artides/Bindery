using Android.Content;

namespace Bindery;

public static partial class BinderyLifecycle
{
    /// <summary>
    /// For <c>Activity.OnNewIntent</c> and for the launch intent in <c>OnCreate</c>: delivers the intent's data URI
    /// to the handlers (<c>BinderyLifecycleObserver.openUrl</c>). Intents without data are ignored.
    /// Fire and forget: failures are written to the console.
    /// </summary>
    public static void NewIntent(Intent? intent)
    {
        if (intent?.DataString is { Length: > 0 } url) Observe(OpenUrlAsync(new Uri(url, UriKind.RelativeOrAbsolute)));
    }

    private static async void Observe(Task task)
    {
        try { await task.ConfigureAwait(false); }
        catch (Exception ex) { Console.Error.WriteLine($"Bindery: lifecycle forwarding failed: {ex.Message}"); }
    }
}
