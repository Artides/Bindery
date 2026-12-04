using Contoso.Greeter.Samples;

namespace Contoso.Greeter.MauiApp;

public sealed class App : Application
{
    protected override Window CreateWindow(IActivationState? activationState) => new(new SelfTestPage());
}

public sealed class SelfTestPage : ContentPage
{
    private readonly Label _label = new() { Text = "Running Bindery self-tests…", HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
    private bool _started;

    public SelfTestPage() => Content = _label;

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (_started) return;
        _started = true;
        var services = IPlatformApplication.Current!.Services;
        var greeter = services.GetRequiredService<IGreeterService>();
#if IOS
        bool exitWhenDone = Environment.GetCommandLineArgs().Contains("--exit") || Foundation.NSProcessInfo.ProcessInfo.Arguments.Contains("--exit");
#else
        bool exitWhenDone = false; // run-emu.sh stops the app itself
#endif
        _ = Task.Run(async () =>
        {
            // The last check disposes the container that holds the Bindery messenger: only that, not the MAUI app.
            var messenger = services.GetRequiredService<Bindery.Runtime.BinderyMessenger>();
            bool ok = await SelfTests.RunAsync(greeter, () => { messenger.Dispose(); return ValueTask.CompletedTask; }, SystemUrl.OpenAsync);
            MainThread.BeginInvokeOnMainThread(() => _label.Text = ok ? "All self-tests passed" : "Self-tests FAILED (see the log)");
            if (exitWhenDone) Environment.Exit(ok ? 0 : 1);
        });
    }
}
