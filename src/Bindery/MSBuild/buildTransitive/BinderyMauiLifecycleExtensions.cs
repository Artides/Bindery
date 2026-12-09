using System;
using System.Linq;
using Bindery.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.LifecycleEvents;

namespace Bindery;

internal static class BinderyMauiLifecycleExtensions
{
    /// <summary>Forwards native MAUI lifecycle events to Bindery once per app builder.</summary>
    internal static MauiAppBuilder UseBinderyLifecycle(this MauiAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (builder.Services.Any(descriptor => descriptor.ServiceType == typeof(Marker)))
            return builder;

        builder.Services.AddSingleton<Marker>();
        return builder.ConfigureLifecycleEvents(Configure);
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
