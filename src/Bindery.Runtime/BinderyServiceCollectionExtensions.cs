using System.Diagnostics.CodeAnalysis;
using Bindery.Runtime;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Microsoft.Extensions.DependencyInjection;

public static class BinderyServiceCollectionExtensions
{
    /// <summary>Registers the Bindery messenger as a singleton. Idempotent.</summary>
    public static IServiceCollection AddBindery(this IServiceCollection services, Action<BinderyOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddOptions();
        if (configure is not null) services.Configure(configure);
        services.TryAddSingleton(static sp => new BinderyMessenger(
            BinderyPlatform.CreateTransport(),
            sp.GetServices<IBinderyModule>(),
            sp.GetServices<ManagedServiceDispatcher>(),
            sp.GetRequiredService<IOptions<BinderyOptions>>().Value,
            sp.GetService<ILoggerFactory>()?.CreateLogger("Bindery")));
        BinderyHostIntegration.Apply(services); // integrations are idempotent
        return services;
    }

    /// <summary>Registers the .NET implementation of a <c>[ManagedService]</c> contract (singleton).</summary>
    public static IServiceCollection AddManagedService<TService, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TImplementation>(this IServiceCollection services)
        where TService : class
        where TImplementation : class, TService
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<TService, TImplementation>();
        return services;
    }
}

internal static class BinderyPlatform
{
    public static IBinderyTransport CreateTransport() =>
#if IOS
        new Bindery.Platforms.AppleTransport();
#elif ANDROID
        new Bindery.Platforms.AndroidTransport();
#else
        throw new PlatformNotSupportedException("Bindery native services are available on iOS and Android only.");
#endif
}
