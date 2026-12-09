using System.ComponentModel;
using Bindery.Runtime;
using Microsoft.Extensions.Logging;

namespace Bindery;

/// <summary>
/// The bridge to the native core, started without a dependency injection container.
/// Use it to reach native services before the container is built (generated <c>Get…</c> extensions),
/// then hand it to the container with <c>services.AddBindery(host)</c>: the container shares its bridge.
/// </summary>
/// <remarks>
/// The native core is one per process, so one host (or one container without a host) may be live at a time.
/// A container that adopts the host owns the bridge from then on: disposing the container stops it.
/// </remarks>
public sealed class BinderyHost : IDisposable
{
    private readonly BinderyMessenger _messenger;

    private BinderyHost(BinderyMessenger messenger) => _messenger = messenger;

    /// <summary>Starts the bridge on this platform.</summary>
    /// <exception cref="InvalidOperationException">Bindery is already running in this process.</exception>
    public static BinderyHost Start(Action<BinderyOptions>? configure = null, ILoggerFactory? loggerFactory = null) =>
        Start(Microsoft.Extensions.DependencyInjection.BinderyPlatform.CreateTransport(), configure, loggerFactory);

    internal static BinderyHost Start(IBinderyTransport transport, Action<BinderyOptions>? configure = null, ILoggerFactory? loggerFactory = null)
    {
        var options = new BinderyOptions();
        configure?.Invoke(options);
        return new BinderyHost(new BinderyMessenger(transport, [], [], options, loggerFactory?.CreateLogger("Bindery")));
    }

    /// <summary>Registers a generated module (once) and returns the messenger for its proxies. Used by generated code.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public BinderyMessenger Use(IBinderyModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        _messenger.Attach([module], []);
        return _messenger;
    }

    /// <summary>Gives the bridge to a container, with the modules and managed services registered there.</summary>
    internal BinderyMessenger Adopt(IEnumerable<IBinderyModule> modules, IEnumerable<ManagedServiceDispatcher> managedServices)
    {
        _messenger.Attach(modules, managedServices);
        return _messenger;
    }

    public void Dispose() => _messenger.Dispose();
}
