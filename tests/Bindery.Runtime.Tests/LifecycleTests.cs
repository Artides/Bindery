using System.Text.Json;

// BinderyLifecycle is process-wide: xunit.runner.json disables parallel test collections in this project.

namespace Bindery.Runtime.Tests;

public class LifecycleTests
{
    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ForwardsUrlToTheReservedService()
    {
        var t = new FakeTransport();
        using var m = FakeTransport.Messenger(t);
        var handled = BinderyLifecycle.OpenUrlAsync(new Uri("greeter://hello?x=1"));
        var req = Parse(t.Next());
        Assert.Equal(("req", "bindery/lifecycle", "openUrl"), (req.GetProperty("t").GetString(), req.GetProperty("svc").GetString(), req.GetProperty("m").GetString()));
        Assert.Equal("greeter://hello?x=1", req.GetProperty("p").GetProperty("url").GetString());
        t.Deliver($$"""{"v":1,"t":"res","id":{{req.GetProperty("id").GetInt64()}},"s":"ok","p":true}""");
        Assert.True(await handled);
    }

    [Fact]
    public async Task BuffersEventsUntilTheMessengerExists()
    {
        var url = BinderyLifecycle.OpenUrlAsync(new Uri("greeter://cold-launch"));
        var push = BinderyLifecycle.RegisteredForRemoteNotificationsAsync(new byte[] { 1, 2, 3 });
        Assert.Equal(2, BinderyLifecycle.BufferedCount);

        var t = new FakeTransport();
        using var m = FakeTransport.Messenger(t);
        Assert.Equal(0, BinderyLifecycle.BufferedCount);
        var first = Parse(t.Next());
        var second = Parse(t.Next());
        Assert.Equal("openUrl", first.GetProperty("m").GetString());
        Assert.Equal("pushToken", second.GetProperty("m").GetString());
        Assert.Equal("AQID", second.GetProperty("p").GetProperty("token").GetString());
        t.Deliver($$"""{"v":1,"t":"res","id":{{first.GetProperty("id").GetInt64()}},"s":"ok","p":false}""");
        t.Deliver($$"""{"v":1,"t":"res","id":{{second.GetProperty("id").GetInt64()}},"s":"ok"}""");
        Assert.False(await url);
        await push;
    }

    [Fact]
    public async Task BufferKeepsTheMostRecentEvents()
    {
        var calls = Enumerable.Range(0, BinderyLifecycle.BufferCapacity + 3)
            .Select(i => BinderyLifecycle.FailedToRegisterForRemoteNotificationsAsync($"e{i}")).ToList();
        Assert.Equal(BinderyLifecycle.BufferCapacity, BinderyLifecycle.BufferedCount);
        var t = new FakeTransport();
        using var m = FakeTransport.Messenger(t);
        var first = Parse(t.Next());
        Assert.Equal("e3", first.GetProperty("p").GetProperty("message").GetString());
        for (int i = 1; i < BinderyLifecycle.BufferCapacity; i++) t.Next();
        Assert.Empty(t.Sent);
        m.Dispose();
        foreach (var c in calls.Skip(3)) await Assert.ThrowsAsync<ObjectDisposedException>(() => c);
        Assert.All(calls.Take(3), c => Assert.False(c.IsCompleted)); // dropped from the buffer: never delivered
    }

    [Fact]
    public async Task NotificationPayloadIsSentAsAnObject()
    {
        var t = new FakeTransport();
        using var m = FakeTransport.Messenger(t);
        var call = BinderyLifecycle.ReceivedRemoteNotificationAsync("""{"aps":{"alert":"hi"},"n":1}""");
        var req = Parse(t.Next());
        Assert.Equal("hi", req.GetProperty("p").GetProperty("userInfo").GetProperty("aps").GetProperty("alert").GetString());
        t.Deliver($$"""{"v":1,"t":"res","id":{{req.GetProperty("id").GetInt64()}},"s":"ok"}""");
        await call;
        Assert.Throws<ArgumentException>(() => { _ = BinderyLifecycle.ReceivedRemoteNotificationAsync("[1]"); });
    }

    [Fact]
    public void DisposedMessengerStopsReceivingEvents()
    {
        var t = new FakeTransport();
        FakeTransport.Messenger(t).Dispose();
        _ = BinderyLifecycle.OpenUrlAsync(new Uri("greeter://later"));
        Assert.Empty(t.Sent);
        Assert.Equal(1, BinderyLifecycle.BufferedCount);
        using var drain = FakeTransport.Messenger(new FakeTransport()); // leave no buffered state behind
    }
}
