using Bindery;
using Microsoft.Extensions.DependencyInjection;

namespace Acme.Device.MauiApp;

public static class MauiProgram
{
    public static Microsoft.Maui.Hosting.MauiApp CreateMauiApp()
    {
        var builder = Microsoft.Maui.Hosting.MauiApp.CreateBuilder();
        builder.UseMauiApp<App>().UseBinderyLifecycle();
        builder.Services.AddBindery().AddAcmeDevice();
        builder.Services.AddTransient<BatteryPage>();
        return builder.Build();
    }
}

public sealed class App(BatteryPage page) : Application
{
    protected override Window CreateWindow(IActivationState? activationState) => new(page);
}
