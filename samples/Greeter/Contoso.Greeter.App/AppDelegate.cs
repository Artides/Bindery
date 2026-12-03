using Microsoft.Extensions.DependencyInjection;

namespace Contoso.Greeter.App;

[Register("AppDelegate")]
public sealed class AppDelegate : UIApplicationDelegate
{
    public static IServiceProvider Services { get; } = new ServiceCollection().AddContosoGreeter().BuildServiceProvider();

    public override bool FinishedLaunching(UIApplication application, NSDictionary? launchOptions) => true;

    public override UISceneConfiguration GetConfiguration(UIApplication application, UISceneSession connectingSceneSession, UISceneConnectionOptions options)
        => new("Default Configuration", connectingSceneSession.Role);
}

[Register("SceneDelegate")]
public sealed class SceneDelegate : UIResponder, IUIWindowSceneDelegate
{
    [Export("window")]
    public UIWindow? Window { get; set; }

    [Export("scene:willConnectToSession:options:")]
    public void WillConnect(UIScene scene, UISceneSession session, UISceneConnectionOptions connectionOptions)
    {
        if (scene is not UIWindowScene windowScene) return;
        var label = new UILabel
        {
            Text = "Running Bindery self-tests…", TextAlignment = UITextAlignment.Center, Lines = 0,
            BackgroundColor = UIColor.SystemBackground, AutoresizingMask = UIViewAutoresizing.All,
        };
        Window = new UIWindow(windowScene) { RootViewController = new UIViewController() };
        label.Frame = Window.Bounds;
        Window.RootViewController.View!.AddSubview(label);
        Window.MakeKeyAndVisible();

        bool exitWhenDone = NSProcessInfo.ProcessInfo.Arguments.Contains("--exit");
        var greeter = AppDelegate.Services.GetRequiredService<IGreeterService>();
        _ = Task.Run(async () =>
        {
            bool ok = await SelfTests.RunAsync(greeter);
            label.BeginInvokeOnMainThread(() => label.Text = ok ? "All self-tests passed" : "Self-tests FAILED (see console)");
            if (exitWhenDone) Environment.Exit(ok ? 0 : 1);
        });
    }
}
