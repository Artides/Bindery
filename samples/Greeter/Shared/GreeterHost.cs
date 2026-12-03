using Bindery;

namespace Contoso.Greeter.Samples;

/// <summary>The app's implementation of the reverse service, called from Swift.</summary>
public sealed class GreeterHost : IGreeterHost
{
    public Task<string> GetUserNameAsync(CancellationToken cancellationToken) => Task.FromResult("Ada");

    public Task<int> ValidateAsync(int value) => value < 0
        ? throw new NativeServiceException("negative", $"{value} is negative", new Dictionary<string, string> { ["value"] = value.ToString() })
        : Task.FromResult(value);
}
