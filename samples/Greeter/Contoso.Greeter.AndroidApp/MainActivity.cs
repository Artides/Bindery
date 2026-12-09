using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Widget;
using Bindery;
using Contoso.Greeter.Samples;
using Microsoft.Extensions.DependencyInjection;

namespace Contoso.Greeter.AndroidApp;

[Activity(Label = "Greeter", MainLauncher = true, Exported = true, LaunchMode = LaunchMode.SingleTop)]
[IntentFilter([Intent.ActionView], Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable], DataScheme = "greeter")]
public sealed class MainActivity : Activity
{
    // The bridge starts before the container, as an app does to initialize a vendor SDK at launch.
    // The self-test bursts 1,000 events at once: above the default 64, the oldest would be dropped (§4.3).
    private static readonly BinderyHost s_host = BinderyHost.Start(o => o.EventBufferCapacity = 2048);

    private static readonly bool s_earlyCalls = SelfTests.SynchronousCallsOnMainThread(s_host.GetGreeterService());

    private static readonly ServiceProvider s_services = new ServiceCollection()
        .AddBindery(s_host)
        .AddContosoGreeter()
        .AddManagedService<IGreeterHost, GreeterHost>()
        .BuildServiceProvider();

    private static bool s_started;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        BinderyLifecycle.NewIntent(Intent); // URL at cold launch: one line
        var label = new TextView(this) { Text = "Running Bindery self-tests…", Gravity = Android.Views.GravityFlags.Center };
        SetContentView(label);
        if (s_started) return;
        s_started = true;

        var greeter = s_services.GetRequiredService<IGreeterService>();
        _ = Task.Run(async () =>
        {
            bool ok = await SelfTests.RunAsync(greeter, s_services.DisposeAsync, SystemUrl.OpenAsync, async () =>
            {
                var result = await greeter.CreatePanelAsync();
                var displayed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                RunOnUiThread(() =>
                {
                    try
                    {
                        var panel = (TextView)result.View;
                        if (panel.Text != "Created in Kotlin") throw new InvalidOperationException("Unexpected native panel");
                        panel.Text = "Updated in C#";
                        SetContentView(panel);
                        displayed.SetResult();
                    }
                    catch (Exception ex) { displayed.SetException(ex); }
                });
                await displayed.Task;
            }, s_earlyCalls);
            RunOnUiThread(() => label.Text = ok ? "All self-tests passed" : "Self-tests FAILED (see logcat)");
        });
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        BinderyLifecycle.NewIntent(intent); // the one-line hook
    }
}
