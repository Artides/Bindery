using System.ComponentModel;
using Bindery.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.LifecycleEvents;

namespace Bindery.Maui;

/// <summary>Connects MAUI lifecycle events to <see cref="BinderyLifecycle"/>.</summary>
public static class BinderyMauiExtensions
{
    /// <summary>
    /// Explicit form, for apps that set <c>BinderyMauiAutoRegister=false</c>. By default the package does this
    /// by itself as soon as a Bindery package is registered.
    /// </summary>
    public static MauiAppBuilder UseBindery(this MauiAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddBinderyMaui();
        return builder;
    }

    /// <summary>Registers the lifecycle forwarding once per service collection.</summary>
    public static IServiceCollection AddBinderyMaui(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (services.Any(d => d.ServiceType == typeof(Marker))) return services;
        services.AddSingleton<Marker>();
        services.AddSingleton(new LifecycleEventRegistration(Configure));
        return services;
    }

    private static void Configure(ILifecycleBuilder events)
    {
#if IOS
        events.AddiOS(ios => ios
            // Cold launch: the URL that started the app comes with the scene connection.
            .SceneWillConnect((scene, session, options) => BinderyLifecycle.OpenUrlContexts(options.UrlContexts))
            // Delivery is asynchronous, so the handler cannot report "handled" here: MAUI gets false.
            .SceneOpenUrl((scene, contexts) => { BinderyLifecycle.OpenUrlContexts(contexts); return false; }));
        // MAUI 11 exposes no push events: push stays one line per hook in the app delegate.
#elif ANDROID
        events.AddAndroid(android => android
            // Cold launch: the intent that started the activity. A recreated activity (rotation, process restore)
            // has saved state and the same intent, already delivered.
            .OnCreate((activity, savedInstanceState) => { if (savedInstanceState is null) BinderyLifecycle.NewIntent(activity.Intent); })
            // A running singleTop/singleTask activity receives the URL here.
            .OnNewIntent((activity, intent) => BinderyLifecycle.NewIntent(intent)));
#endif
    }

    private sealed class Marker;
}

/// <summary>Called by the module initializer that Bindery.Maui injects into the app (buildTransitive targets).</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class BinderyMauiBootstrap
{
    private static readonly Action<IServiceCollection> s_integration = static s => s.AddBinderyMaui();

    public static void Enable() => BinderyHostIntegration.Register(s_integration);
}
