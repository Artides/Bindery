using System.Text;
using System.Text.Json;

namespace Bindery.Runtime.Tests;

public class MessengerTests
{
    private static (long Id, string Type) Header(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return (doc.RootElement.GetProperty("id").GetInt64(), doc.RootElement.GetProperty("t").GetString()!);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CorrelatesOutOfOrderResponses()
    {
        var t = new FakeTransport();
        using var m = FakeTransport.Messenger(t);
        var first = m.InvokeAsync("s/x", "a", null, BinderyJson.ReadInt32, Ct);
        var second = m.InvokeAsync("s/x", "b", null, BinderyJson.ReadInt32, Ct);
        var (id1, _) = Header(t.Next());
        var (id2, _) = Header(t.Next());
        t.Deliver($$"""{"v":1,"t":"res","id":{{id2}},"s":"ok","p":2}""");
        t.Deliver($$"""{"v":1,"t":"res","id":{{id1}},"s":"ok","p":1}""");
        Assert.Equal(1, await first);
        Assert.Equal(2, await second);
        Assert.Equal(0, m.PendingCount);
    }

    [Fact]
    public async Task MapsStatusesToExceptions()
    {
        var t = new FakeTransport();
        using var m = FakeTransport.Messenger(t);

        var error = m.InvokeAsync("s/x", "a", null, Ct);
        t.Deliver($$$$"""{"v":1,"t":"res","id":{{{{Header(t.Next()).Id}}}},"s":"error","e":{"code":"quota","message":"Too many","details":{"n":"3"}}}""");
        var ex = await Assert.ThrowsAsync<NativeServiceException>(() => error);
        Assert.Equal(("quota", "Too many", "3"), (ex.Code, ex.Message, ex.Details["n"]));

        var missing = m.InvokeAsync("s/x", "later", null, Ct);
        t.Deliver($$"""{"v":1,"t":"res","id":{{Header(t.Next()).Id}},"s":"notImplemented"}""");
        var ni = await Assert.ThrowsAsync<NativeMethodNotImplementedException>(() => missing);
        Assert.Equal(("s/x", "later"), (ni.ServiceId, ni.MethodId));

        var protocol = m.InvokeAsync("s/x", "a", null, Ct);
        t.Deliver($$$$"""{"v":1,"t":"res","id":{{{{Header(t.Next()).Id}}}},"s":"protocolError","e":{"code":"BND9004","message":"bad"}}""");
        Assert.Equal(BinderyErrorCodes.Codec, (await Assert.ThrowsAsync<BinderyProtocolException>(() => protocol)).Code);
    }

    [Fact]
    public async Task BadResultPayloadIsACodecError()
    {
        var t = new FakeTransport();
        using var m = FakeTransport.Messenger(t);
        var call = m.InvokeAsync("s/x", "a", null, BinderyJson.ReadInt32, Ct);
        t.Deliver($$"""{"v":1,"t":"res","id":{{Header(t.Next()).Id}},"s":"ok","p":"text"}""");
        Assert.Equal(BinderyErrorCodes.Codec, (await Assert.ThrowsAsync<BinderyProtocolException>(() => call)).Code);
    }

    [Fact]
    public async Task CancellationSendsCancelAndDropsTheLateResponse()
    {
        var t = new FakeTransport();
        using var m = FakeTransport.Messenger(t);
        using var cts = new CancellationTokenSource();
        var call = m.InvokeAsync("s/x", "slow", null, BinderyJson.ReadInt32, cts.Token);
        long id = Header(t.Next()).Id;
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
        Assert.Equal((id, "cancel"), Header(t.Next()));
        t.Deliver($$"""{"v":1,"t":"res","id":{{id}},"s":"ok","p":1}"""); // ignored
        Assert.Equal(0, m.PendingCount);
    }

    [Fact]
    public async Task LateNativeViewIsDroppedBeforeAcquiringItsReference()
    {
        var t = new FakeTransport();
        using var m = FakeTransport.Messenger(t);
        using var cts = new CancellationTokenSource();
        var call = m.InvokeNativeViewAsync("s/x", "panel", null, cts.Token);
        long id = Header(t.Next()).Id;

        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
        Assert.Equal((id, "cancel"), Header(t.Next()));
        t.Deliver($$"""{"v":1,"t":"res","id":{{id}},"s":"ok"}""",
            () => throw new InvalidOperationException("Late view reference was acquired"));
        Assert.Equal(0, m.PendingCount);
    }

    [Fact]
    public async Task SuccessfulNativeViewResponseRequiresAnAttachedView()
    {
        var t = new FakeTransport();
        using var m = FakeTransport.Messenger(t);
        var call = m.InvokeNativeViewAsync("s/x", "panel", null, Ct);
        t.Deliver($$"""{"v":1,"t":"res","id":{{Header(t.Next()).Id}},"s":"ok"}""");
        Assert.Equal(BinderyErrorCodes.Codec, (await Assert.ThrowsAsync<BinderyProtocolException>(() => call)).Code);
    }

    [Fact]
    public async Task AlreadyCancelledTokenSendsNothing()
    {
        var t = new FakeTransport();
        using var m = FakeTransport.Messenger(t);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => m.InvokeAsync("s/x", "a", null, new CancellationToken(true)));
        Assert.Empty(t.Sent);
    }

    [Fact]
    public async Task DisposeFailsPendingCalls()
    {
        var t = new FakeTransport();
        var m = FakeTransport.Messenger(t);
        var call = m.InvokeAsync("s/x", "a", null, Ct);
        m.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => call);
        Assert.True(t.Stopped);
        Assert.Throws<ObjectDisposedException>(() => { _ = m.InvokeAsync("s/x", "a", null, Ct); });
    }

    [Fact]
    public void MalformedInboundMessagesAreDropped()
    {
        var t = new FakeTransport();
        using var m = FakeTransport.Messenger(t);
        t.Deliver("garbage");
        t.Deliver("""{"v":9,"t":"res","id":1,"s":"ok"}""");
        Assert.Equal(0, m.PendingCount);
    }

    [Theory]
    [InlineData(-1, BinderyErrorCodes.AbiMismatch)]
    [InlineData(-2, BinderyErrorCodes.DuplicateService)]
    [InlineData(-3, BinderyErrorCodes.BridgeInitialization)]
    public void ModuleRegistrationFailuresAreReported(int rc, string code)
    {
        var ex = Assert.Throws<BinderyProtocolException>(() => FakeTransport.Messenger(new FakeTransport(), [new FakeModule("m", rc)]));
        Assert.Equal(code, ex.Code);
    }

    [Fact]
    public void ModulesRegisterOnce()
    {
        var module = new FakeModule("m", 0);
        using var m = FakeTransport.Messenger(new FakeTransport(), [module]);
        Assert.Equal(1, module.Calls);
    }

    [Fact]
    public async Task StreamsEventsUntilEnd()
    {
        var t = new FakeTransport();
        using var m = FakeTransport.Messenger(t);
        var received = new List<int>();
        var consume = Task.Run(async () =>
        {
            await foreach (var v in m.StreamAsync("s/x", "ticks", null, BinderyJson.ReadInt32, Ct)) received.Add(v);
        }, Ct);
        long id = Header(t.Next()).Id;
        for (int i = 0; i < 5; i++) t.Deliver($$"""{"v":1,"t":"evt","id":{{id}},"p":{{i}}}""");
        t.Deliver($$"""{"v":1,"t":"end","id":{{id}},"s":"ok"}""");
        await consume;
        Assert.Equal([0, 1, 2, 3, 4], received);
    }

    [Fact]
    public async Task SlowConsumerLosesTheOldestEvents()
    {
        var t = new FakeTransport();
        using var m = FakeTransport.Messenger(t, options: new BinderyOptions { EventBufferCapacity = 4 });
        await using var e = m.StreamAsync("s/x", "burst", null, BinderyJson.ReadInt32, Ct).GetAsyncEnumerator(Ct);
        var first = e.MoveNextAsync(); // starts the call
        long id = Header(t.Next()).Id;
        for (int i = 0; i < 10; i++) t.Deliver($$"""{"v":1,"t":"evt","id":{{id}},"p":{{i}}}""");
        t.Deliver($$"""{"v":1,"t":"end","id":{{id}},"s":"ok"}""");
        var received = new List<int>();
        for (bool more = await first; more; more = await e.MoveNextAsync()) received.Add(e.Current);
        // The pending first MoveNext can take an item or two while the burst arrives; the newest four always survive.
        Assert.Equal([6, 7, 8, 9], received.TakeLast(4));
        Assert.True(received.Count < 10, $"nothing was dropped: {string.Join(",", received)}");
        Assert.Equal(received.Order(), received);
    }

    [Fact]
    public async Task StreamEarlyExitSendsCancel()
    {
        var t = new FakeTransport();
        using var m = FakeTransport.Messenger(t);
        var consume = Task.Run(async () =>
        {
            await foreach (var v in m.StreamAsync("s/x", "ticks", null, BinderyJson.ReadInt32, Ct)) return v;
            return -1;
        }, Ct);
        long id = Header(t.Next()).Id;
        t.Deliver($$"""{"v":1,"t":"evt","id":{{id}},"p":7}""");
        Assert.Equal(7, await consume);
        Assert.Equal((id, "cancel"), Header(t.Next()));
    }

    [Fact]
    public async Task StreamErrorEndsWithException()
    {
        var t = new FakeTransport();
        using var m = FakeTransport.Messenger(t);
        var consume = Task.Run(async () =>
        {
            await foreach (var _ in m.StreamAsync("s/x", "ticks", null, BinderyJson.ReadInt32, Ct)) { }
        }, Ct);
        t.Deliver($$$$"""{"v":1,"t":"end","id":{{{{Header(t.Next()).Id}}}},"s":"error","e":{"code":"gone","message":"sensor lost"}}""");
        Assert.Equal("gone", (await Assert.ThrowsAsync<NativeServiceException>(() => consume)).Code);
    }

    [Fact]
    public void ManagedServicesAnswerInboundRequests()
    {
        var t = new FakeTransport();
        using var m = FakeTransport.Messenger(t, managed: [new EchoDispatcher()]);
        t.Deliver("""{"v":1,"t":"req","id":100,"svc":"app/echo","m":"echo","p":{"text":"hi"}}""");
        Assert.Equal("""{"v":1,"t":"res","id":100,"s":"ok","p":"hi"}""", Normalize(t.Next()));

        t.Deliver("""{"v":1,"t":"req","id":101,"svc":"app/echo","m":"boom","p":{}}""");
        using (var doc = JsonDocument.Parse(t.Next()))
        {
            Assert.Equal("error", doc.RootElement.GetProperty("s").GetString());
            var e = doc.RootElement.GetProperty("e");
            Assert.Equal(NativeServiceException.UnhandledCode, e.GetProperty("code").GetString());
            Assert.Equal("System.InvalidOperationException", e.GetProperty("details").GetProperty("type").GetString());
        }

        t.Deliver("""{"v":1,"t":"req","id":102,"svc":"app/echo","m":"nope","p":{}}""");
        Assert.Contains("\"s\":\"notImplemented\"", t.Next());
        t.Deliver("""{"v":1,"t":"req","id":103,"svc":"app/unknown","m":"x","p":{}}""");
        Assert.Contains("\"s\":\"notImplemented\"", t.Next());
    }

    [Fact]
    public void InboundCancelCancelsTheManagedHandler()
    {
        var t = new FakeTransport();
        using var m = FakeTransport.Messenger(t, managed: [new EchoDispatcher()]);
        t.Deliver("""{"v":1,"t":"req","id":5,"svc":"app/echo","m":"wait","p":{}}""");
        Assert.True(EchoDispatcher.Waiting.Wait(TimeSpan.FromSeconds(5), Ct));
        t.Deliver("""{"v":1,"t":"cancel","id":5}""");
        Assert.Contains("\"s\":\"cancelled\"", t.Next());
    }

    [Fact]
    public void DuplicateManagedServiceIsRejected()
    {
        var ex = Assert.Throws<BinderyProtocolException>(() => FakeTransport.Messenger(new FakeTransport(), managed: [new EchoDispatcher(), new EchoDispatcher()]));
        Assert.Equal(BinderyErrorCodes.DuplicateService, ex.Code);
    }

    [Fact]
    public async Task ManyConcurrentCallsAllComplete()
    {
        var t = new FakeTransport();
        using var m = FakeTransport.Messenger(t);
        var calls = Enumerable.Range(0, 1000).Select(_ => m.InvokeAsync("s/x", "a", null, BinderyJson.ReadInt64, Ct)).ToList();
        var native = Task.Run(() =>
        {
            for (int i = 0; i < calls.Count; i++)
            {
                long id = Header(t.Next()).Id;
                ThreadPool.QueueUserWorkItem(_ => t.Deliver($$"""{"v":1,"t":"res","id":{{id}},"s":"ok","p":{{id * 10}}}"""));
            }
        }, Ct);
        var results = await Task.WhenAll(calls);
        await native;
        Assert.Equal(1000, results.Distinct().Count());
        Assert.All(results, r => Assert.Equal(0, r % 10));
    }

    private static string Normalize(string json) => JsonSerializer.Serialize(JsonDocument.Parse(json).RootElement);

    private sealed class EchoDispatcher : ManagedServiceDispatcher
    {
        public static readonly SemaphoreSlim Waiting = new(0);
        public override string ServiceId => "app/echo";

        public override async ValueTask<byte[]> DispatchAsync(long id, string method, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
        {
            switch (method)
            {
                case "echo":
                    using (var doc = JsonDocument.Parse(payload))
                    {
                        string text = doc.RootElement.GetProperty("text").GetString()!;
                        return Ok(id, w => w.WriteStringValue(text));
                    }
                case "boom": throw new InvalidOperationException("kaboom");
                case "wait":
                    Waiting.Release();
                    await Task.Delay(Timeout.Infinite, cancellationToken);
                    return Ok(id);
                default: throw NotImplemented(method);
            }
        }
    }
}
