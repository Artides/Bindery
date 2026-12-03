using Foundation;
using UIKit;

namespace Contoso.Greeter.Samples;

/// <summary>Opens a URL through iOS, as another app would: it comes back through the scene delegate.</summary>
public static class SystemUrl
{
    public static Task OpenAsync(string url)
    {
        var opened = new TaskCompletionSource();
        UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            UIApplication.SharedApplication.OpenUrl(new NSUrl(url), new UIApplicationOpenUrlOptions(), ok =>
            {
                if (ok) opened.TrySetResult();
                else opened.TrySetException(new InvalidOperationException($"iOS refused to open {url}"));
            }));
        return opened.Task;
    }
}
