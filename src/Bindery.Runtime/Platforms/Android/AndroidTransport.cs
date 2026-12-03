using Bindery.Runtime;

namespace Bindery.Platforms;

/// <summary>Android bridge (D4, D5). Implemented in M4.</summary>
internal sealed class AndroidTransport : IBinderyTransport
{
    public void Start(Action<byte[]> receiver) =>
        throw new PlatformNotSupportedException("The Bindery Android bridge arrives in milestone M4.");

    public void Send(ReadOnlySpan<byte> message) => throw new PlatformNotSupportedException();

    public void Stop() { }
}
