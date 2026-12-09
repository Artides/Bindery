using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace Bindery.Runtime.Tests;

public class SynchronousCallTests
{
    private static string Reply(string request, string tail)
    {
        using var doc = JsonDocument.Parse(request);
        Assert.Equal("call", doc.RootElement.GetProperty("t").GetString());
        return $$"""{"v":1,"t":"res","id":{{doc.RootElement.GetProperty("id").GetInt64()}},{{tail}}}""";
    }

    [Fact]
    public void ReturnsTheValueDeliveredInsideSend()
    {
        var t = new FakeTransport { Inline = r => Reply(r, "\"s\":\"ok\",\"p\":7") };
        using var m = FakeTransport.Messenger(t);
        int thread = 0;
        int result = m.Invoke("s/x", "get", null, (ref Utf8JsonReader r) => { thread = Environment.CurrentManagedThreadId; return BinderyJson.ReadInt32(ref r); });
        Assert.Equal(7, result);
        Assert.Equal(Environment.CurrentManagedThreadId, thread);
        Assert.Equal(0, m.PendingCount);
    }

    [Fact]
    public void VoidCallCompletes()
    {
        var t = new FakeTransport { Inline = r => Reply(r, "\"s\":\"ok\"") };
        using var m = FakeTransport.Messenger(t);
        m.Invoke("s/x", "do", w => { w.WriteStartObject(); w.WriteNumber("n", 1); w.WriteEndObject(); });
        Assert.Contains("\"p\":{\"n\":1}", t.Next());
    }

    [Fact]
    public void NativeErrorsAreThrownToTheCaller()
    {
        var t = new FakeTransport { Inline = r => Reply(r, "\"s\":\"error\",\"e\":{\"code\":\"quota\",\"message\":\"Too many\"}") };
        using var m = FakeTransport.Messenger(t);
        var ex = Assert.Throws<NativeServiceException>(() => m.Invoke("s/x", "do", null));
        Assert.Equal("quota", ex.Code);

        t.Inline = r => Reply(r, "\"s\":\"notImplemented\"");
        Assert.Throws<NativeMethodNotImplementedException>(() => m.Invoke("s/x", "do", null));
    }

    [Fact]
    public void ACoreThatDoesNotAnswerInlineIsAProtocolError()
    {
        var t = new FakeTransport();
        using var m = FakeTransport.Messenger(t);
        var ex = Assert.Throws<BinderyProtocolException>(() => m.Invoke("s/x", "do", null));
        Assert.Equal(BinderyErrorCodes.SynchronousCallNotCompleted, ex.Code);
        Assert.Equal(0, m.PendingCount);
    }

    [Fact]
    public void HostServesCallsBeforeTheContainerAndIsSharedWithIt()
    {
        var t = new FakeTransport { Inline = r => r.Contains("\"call\"") ? Reply(r, "\"s\":\"ok\",\"p\":1") : null };
        var early = new FakeModule("early", 0);
        var late = new FakeModule("late", 0);
        var host = BinderyHost.Start(t);
        var messenger = host.Use(early);
        Assert.Same(messenger, host.Use(early));
        Assert.Equal(1, messenger.Invoke("s/x", "get", null, BinderyJson.ReadInt32));

        var services = new ServiceCollection();
        services.AddSingleton<IBinderyModule>(early).AddSingleton<IBinderyModule>(late);
        using (var provider = services.AddBindery().AddBindery(host).BuildServiceProvider())
        {
            Assert.Same(messenger, provider.GetRequiredService<BinderyMessenger>());
            Assert.Equal((1, 1), (early.Calls, late.Calls));
        }
        Assert.True(t.Stopped); // the adopting container owns the bridge
    }
}
