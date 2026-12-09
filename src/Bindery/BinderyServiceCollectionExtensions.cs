using System.Diagnostics.CodeAnalysis;
using Bindery;
using Bindery.Runtime;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Microsoft.Extensions.DependencyInjection;

public static class BinderyServiceCollectionExtensions
{
    /// <summary>
    /// Registers the Bindery messenger as a singleton. Idempotent. When a <see cref="BinderyHost"/> is registered
    /// (in any order), the container shares its bridge and <paramref name="configure"/> is ignored.
    /// </summary>
    public static IServiceCollection AddBindery(this IServiceCollection services, Action<BinderyOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddOptions();
        if (configure is not null) services.Configure(configure);
        services.TryAddSingleton(static sp => sp.GetService<BinderyHost>() is { } host
            ? host.Adopt(sp.GetServices<IBinderyModule>(), sp.GetServices<ManagedServiceDispatcher>())
            : new BinderyMessenger(
                BinderyPlatform.CreateTransport(),
                sp.GetServices<IBinderyModule>(),
                sp.GetServices<ManagedServiceDispatcher>(),
                sp.GetRequiredService<IOptions<BinderyOptions>>().Value,
                sp.GetService<ILoggerFactory>()?.CreateLogger("Bindery")));
        return services;
    }

    /// <summary>Registers a host started before the container: native services resolved here use its bridge.</summary>
    public static IServiceCollection AddBindery(this IServiceCollection services, BinderyHost host)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(host);
        services.TryAddSingleton(host);
        return services.AddBindery();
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
