using Foundation;
using UIKit;

namespace Bindery;

public static partial class BinderyLifecycle
{
    /// <summary>
    /// For <c>scene:openURLContexts:</c> and for <c>UISceneConnectionOptions.UrlContexts</c> at cold launch.
    /// Fire and forget: failures are written to the console.
    /// </summary>
    public static void OpenUrlContexts(NSSet<UIOpenUrlContext>? contexts)
    {
        if (contexts is null) return;
        foreach (var context in contexts)
            if (context.Url?.AbsoluteString is { } url) Observe(OpenUrlAsync(new Uri(url, UriKind.RelativeOrAbsolute)));
    }

    /// <summary>For <c>application:openURL:options:</c>.</summary>
    public static Task<bool> OpenUrlAsync(NSUrl url) =>
        OpenUrlAsync(new Uri(url.AbsoluteString ?? throw new ArgumentException("the URL has no string form", nameof(url)), UriKind.RelativeOrAbsolute));

    /// <summary>For <c>application:didRegisterForRemoteNotificationsWithDeviceToken:</c>.</summary>
    public static Task RegisteredForRemoteNotificationsAsync(NSData deviceToken) =>
        RegisteredForRemoteNotificationsAsync(deviceToken.ToArray());

    /// <summary>For <c>application:didFailToRegisterForRemoteNotificationsWithError:</c>.</summary>
    public static Task FailedToRegisterForRemoteNotificationsAsync(NSError error) =>
        FailedToRegisterForRemoteNotificationsAsync(error.LocalizedDescription);

    /// <summary>For <c>application:didReceiveRemoteNotification:fetchCompletionHandler:</c>.</summary>
    public static Task ReceivedRemoteNotificationAsync(NSDictionary userInfo)
    {
        var json = NSJsonSerialization.Serialize(userInfo, 0, out var error);
        if (error is not null || json is null) throw new ArgumentException($"the notification payload is not JSON: {error?.LocalizedDescription}", nameof(userInfo));
        return ReceivedRemoteNotificationAsync(json.ToString());
    }

    private static async void Observe(Task task)
    {
        try { await task.ConfigureAwait(false); }
        catch (Exception ex) { Console.Error.WriteLine($"Bindery: lifecycle forwarding failed: {ex.Message}"); }
    }
}
