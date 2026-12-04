using Android.Content;

namespace Contoso.Greeter.Samples;

/// <summary>Opens a URL through Android, as another app would: it comes back through the activity's OnNewIntent.</summary>
public static class SystemUrl
{
    public static Task OpenAsync(string url)
    {
        var context = Android.App.Application.Context;
        var intent = new Intent(Intent.ActionView, Android.Net.Uri.Parse(url));
        intent.SetPackage(context.PackageName);
        intent.AddFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop);
        context.StartActivity(intent);
        return Task.CompletedTask;
    }
}
