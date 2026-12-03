using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;

namespace Bindery.Runtime;

/// <summary>
/// Host adapters (Bindery.Maui) register here, usually from a module initializer injected into the app at build
/// time; <c>AddBindery</c> applies them to the app's service collection. No reflection, so trimming stays safe.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class BinderyHostIntegration
{
    private static readonly object s_gate = new();
    private static readonly List<Action<IServiceCollection>> s_integrations = [];

    public static void Register(Action<IServiceCollection> integration)
    {
        ArgumentNullException.ThrowIfNull(integration);
        lock (s_gate) if (!s_integrations.Contains(integration)) s_integrations.Add(integration);
    }

    internal static void Apply(IServiceCollection services)
    {
        Action<IServiceCollection>[] integrations;
        lock (s_gate) integrations = [.. s_integrations];
        foreach (var integration in integrations) integration(services);
    }
}
