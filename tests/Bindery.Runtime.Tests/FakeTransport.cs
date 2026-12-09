using System.Collections.Concurrent;
using System.Text;
using Bindery.Runtime;

namespace Bindery.Runtime.Tests;

/// <summary>An in-memory native side: records what .NET sends and lets the test answer.</summary>
internal sealed class FakeTransport : IBinderyTransport
{
    private Action<byte[], Func<NativeView>?>? _receiver;
    public BlockingCollection<string> Sent { get; } = new();
    public bool Stopped { get; private set; }

    public void Start(Action<byte[], Func<NativeView>?> receiver) => _receiver = receiver;
    /// <summary>Answers a message from inside <c>Send</c>, as the native core does for a <c>call</c>.</summary>
    public Func<string, string?>? Inline { get; set; }

    public void Send(ReadOnlySpan<byte> message)
    {
        string json = Encoding.UTF8.GetString(message);
        Sent.Add(json);
        if (Inline?.Invoke(json) is { } reply) Deliver(reply);
    }

    public void Stop() => Stopped = true;

    public void Deliver(string json, Func<NativeView>? view = null) => _receiver!(Encoding.UTF8.GetBytes(json), view);

    public string Next(TimeSpan? timeout = null) =>
        Sent.TryTake(out var m, timeout ?? TimeSpan.FromSeconds(5)) ? m : throw new TimeoutException("nothing sent");

    public static BinderyMessenger Messenger(FakeTransport t, IEnumerable<IBinderyModule>? modules = null,
        IEnumerable<ManagedServiceDispatcher>? managed = null, BinderyOptions? options = null) =>
        new(t, modules ?? [], managed ?? [], options ?? new BinderyOptions(), null);
}

internal sealed class FakeModule(string name, int result) : IBinderyModule
{
    public string Name => name;
    public int Calls { get; private set; }
    public int Register() { Calls++; return result; }
}
