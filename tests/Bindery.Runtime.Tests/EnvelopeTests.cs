using System.Text;
using System.Text.Json;

namespace Bindery.Runtime.Tests;

public class EnvelopeTests
{
    private static byte[] B(string s) => Encoding.UTF8.GetBytes(s);

    [Fact]
    public void ParsesResponseAndLocatesPayload()
    {
        var msg = B("""{"v":1,"t":"res","id":7,"s":"ok","p":{"a":[1,2]},"future":{"x":1}}""");
        var h = EnvelopeHeader.Parse(msg);
        Assert.Equal(MessageType.Response, h.Type);
        Assert.Equal(7, h.Id);
        Assert.Equal(ResponseStatus.Ok, h.Status);
        Assert.Equal("""{"a":[1,2]}""", Encoding.UTF8.GetString(h.Payload(msg)));
    }

    [Fact]
    public void ParsesRequestWithPayloadBeforeHeaderFields()
    {
        var msg = B("""{"p":"x","m":"greet","svc":"a/b","id":3,"t":"req","v":1}""");
        var h = EnvelopeHeader.Parse(msg);
        Assert.Equal((MessageType.Request, "a/b", "greet"), (h.Type, h.Service, h.Method));
        Assert.Equal("\"x\"", Encoding.UTF8.GetString(h.Payload(msg)));
    }

    [Fact]
    public void ParsesErrorInfo()
    {
        var h = EnvelopeHeader.Parse(B("""{"v":1,"t":"res","id":1,"s":"error","e":{"code":"quota","message":"no","details":{"k":"v"}}}"""));
        Assert.Equal(ResponseStatus.Error, h.Status);
        Assert.Equal("quota", h.Error!.Value.Code);
        Assert.Equal("v", h.Error.Value.Details["k"]);
    }

    [Fact]
    public void RejectsOtherProtocolVersions()
    {
        var ex = Assert.Throws<BinderyProtocolException>(() => EnvelopeHeader.Parse(B("""{"v":2,"t":"res","id":1,"s":"ok"}""")));
        Assert.Equal(BinderyErrorCodes.ProtocolVersion, ex.Code);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"v":1,"t":"bogus","id":1}""")]
    [InlineData("""{"v":1,"t":"res"}""")]
    public void RejectsMalformedMessages(string json)
    {
        var ex = Assert.Throws<BinderyProtocolException>(() => EnvelopeHeader.Parse(B(json)));
        Assert.Equal(BinderyErrorCodes.MalformedMessage, ex.Code);
    }

    [Fact]
    public void WriterProducesParsableRequest()
    {
        var msg = EnvelopeWriter.Request(42, "svc/x", "m", w => { w.WriteStartObject(); w.WriteNumber("n", 1); w.WriteEndObject(); });
        var h = EnvelopeHeader.Parse(msg);
        Assert.Equal((MessageType.Request, 42L, "svc/x", "m"), (h.Type, h.Id, h.Service, h.Method));
        using var doc = JsonDocument.Parse(h.Payload(msg).ToArray());
        Assert.Equal(1, doc.RootElement.GetProperty("n").GetInt32());
    }

    [Fact]
    public void WriterProducesErrorStatus()
    {
        var msg = EnvelopeWriter.Status(5, "error", new ErrorInfo("c", "m \"q\"", new Dictionary<string, string> { ["d"] = "1" }));
        var h = EnvelopeHeader.Parse(msg);
        Assert.Equal(ResponseStatus.Error, h.Status);
        Assert.Equal("m \"q\"", h.Error!.Value.Message);
        Assert.False(h.HasPayload);
    }
}
