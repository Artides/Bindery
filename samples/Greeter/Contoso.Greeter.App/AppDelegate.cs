using Bindery;
using Contoso.Greeter.Samples;
using Microsoft.Extensions.DependencyInjection;

namespace Contoso.Greeter.App;

[Register("AppDelegate")]
public sealed class AppDelegate : UIApplicationDelegate
{
    // The bridge starts before the container, as an app does to initialize a vendor SDK at launch.
    // The self-test bursts 1,000 events at once: above the default 64, the oldest would be dropped (§4.3).
    private static readonly BinderyHost s_host = BinderyHost.Start(o => o.EventBufferCapacity = 2048);

    public static bool EarlyCalls { get; } = SelfTests.SynchronousCallsOnMainThread(s_host.GetGreeterService());

    public static ServiceProvider Services { get; } = new ServiceCollection()
        .AddBindery(s_host)
        .AddContosoGreeter()
        .AddManagedService<IGreeterHost, GreeterHost>()
        .BuildServiceProvider();

    public override bool FinishedLaunching(UIApplication application, NSDictionary? launchOptions) => true;

    public override UISceneConfiguration GetConfiguration(UIApplication application, UISceneSession connectingSceneSession, UISceneConnectionOptions options)
        => new("Default Configuration", connectingSceneSession.Role);

    // Push hooks: one line each (not exercised by the simulator self-test).
    public override void RegisteredForRemoteNotifications(UIApplication application, NSData deviceToken)
        => _ = BinderyLifecycle.RegisteredForRemoteNotificationsAsync(deviceToken);

    public override void FailedToRegisterForRemoteNotifications(UIApplication application, NSError error)
        => _ = BinderyLifecycle.FailedToRegisterForRemoteNotificationsAsync(error);
}

[Register("SceneDelegate")]
public sealed class SceneDelegate : UIResponder, IUIWindowSceneDelegate
{
    [Export("window")]
    public UIWindow? Window { get; set; }

    [Export("scene:willConnectToSession:options:")]
    public void WillConnect(UIScene scene, UISceneSession session, UISceneConnectionOptions connectionOptions)
    {
        BinderyLifecycle.OpenUrlContexts(connectionOptions.UrlContexts); // URL at cold launch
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
            bool ok = await SelfTests.RunAsync(greeter, AppDelegate.Services.DisposeAsync, SystemUrl.OpenAsync, async () =>
            {
                var result = await greeter.CreatePanelAsync();
                InvokeOnMainThread(() =>
                {
                    var panel = (UILabel)result.View;
                    if (panel.Text != "Created in Swift") throw new InvalidOperationException("Unexpected native panel");
                    panel.Text = "Updated in C#";
                    var host = label.Superview!;
                    panel.Frame = host.Bounds;
                    panel.AutoresizingMask = UIViewAutoresizing.All;
                    host.AddSubview(panel);
                    label.Hidden = true;
                });
            }, AppDelegate.EarlyCalls);
            if (!ok) label.BeginInvokeOnMainThread(() =>
            {
                label.Text = "Self-tests FAILED (see console)";
                label.Hidden = false;
                label.Superview?.BringSubviewToFront(label);
            });
            if (exitWhenDone) Environment.Exit(ok ? 0 : 1);
        });
    }

    [Export("scene:openURLContexts:")]
    public void OpenUrlContexts(UIScene scene, NSSet<UIOpenUrlContext> urlContexts)
        => BinderyLifecycle.OpenUrlContexts(urlContexts); // the one-line hook
}
