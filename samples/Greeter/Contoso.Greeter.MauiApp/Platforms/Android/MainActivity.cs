using Android.App;
using Android.Content;
using Android.Content.PM;

namespace Contoso.Greeter.MauiApp;

// UseBinderyLifecycle in MauiProgram registers the launch and OnNewIntent callbacks.
[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, Exported = true, LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
[IntentFilter([Intent.ActionView], Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable], DataScheme = "greeter")]
public class MainActivity : MauiAppCompatActivity
{
}
