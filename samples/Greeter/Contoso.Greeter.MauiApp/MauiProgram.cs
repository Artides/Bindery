using Contoso.Greeter.Samples;

namespace Contoso.Greeter.MauiApp;

public static class MauiProgram
{
    public static Microsoft.Maui.Hosting.MauiApp CreateMauiApp()
    {
        var builder = Microsoft.Maui.Hosting.MauiApp.CreateBuilder();
        builder.UseMauiApp<App>();
        // The only Bindery code of the app: no lifecycle hooks, Bindery.Maui connects them.
        builder.Services
            .AddBindery(o => o.EventBufferCapacity = 2048) // the self-test bursts 1,000 events
            .AddContosoGreeter()
            .AddManagedService<IGreeterHost, GreeterHost>();
        return builder.Build();
    }
}
