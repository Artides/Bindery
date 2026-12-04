using System.Buffers;
using System.Text.Json;

namespace Bindery.Runtime;

/// <summary>Writes the payload of a message (<c>p</c>): an object of parameters or a return value.</summary>
public delegate void PayloadWriter(Utf8JsonWriter writer);

/// <summary>Reads a payload value; the reader is positioned on its first token.</summary>
public delegate T PayloadReader<T>(ref Utf8JsonReader reader);

internal enum MessageType : byte { Request, Response, Cancel, Event, End }

internal enum ResponseStatus : byte { Ok, Error, NotImplemented, Cancelled, ProtocolError }

internal readonly record struct ErrorInfo(string Code, string Message, IReadOnlyDictionary<string, string> Details);

/// <summary>Stable runtime error codes (BND9xxx), reported in exceptions.</summary>
public static class BinderyErrorCodes
{
    public const string ProtocolVersion = "BND9001";
    public const string DuplicateService = "BND9002";
    public const string MalformedMessage = "BND9003";
    public const string Codec = "BND9004";
    public const string AbiMismatch = "BND9005";
    public const string BridgeInitialization = "BND9006";
    /// <summary>Android: the process died while an external activity was in front; its result is lost (R11). Logged natively.</summary>
    public const string ActivityResultLost = "BND9007";
}

/// <summary>
/// The header of a message. The payload is located (offset/length into the message) but not decoded,
/// so the generated codec reads it directly with the expected type.
/// </summary>
internal ref struct EnvelopeHeader
{
    public const int ProtocolVersion = 1;

    public int Version;
    public MessageType Type;
    public long Id;
    public string? Service;
    public string? Method;
    public ResponseStatus Status;
    public ErrorInfo? Error;
    public int PayloadStart;
    public int PayloadLength;

    public readonly bool HasPayload => PayloadLength > 0;

    public static EnvelopeHeader Parse(ReadOnlySpan<byte> message)
    {
        var h = new EnvelopeHeader { Version = -1, PayloadStart = -1 };
        bool hasType = false, hasId = false;
        try
        {
            var r = new Utf8JsonReader(message);
            if (!r.Read() || r.TokenType != JsonTokenType.StartObject) throw Malformed("message is not a JSON object");
            while (r.Read() && r.TokenType == JsonTokenType.PropertyName)
            {
                if (r.ValueTextEquals("p"u8))
                {
                    r.Read();
                    int start = (int)r.TokenStartIndex;
                    r.Skip();
                    h.PayloadStart = start;
                    h.PayloadLength = (int)r.BytesConsumed - start;
                    continue;
                }
                if (r.ValueTextEquals("v"u8)) { r.Read(); h.Version = r.GetInt32(); }
                else if (r.ValueTextEquals("t"u8)) { r.Read(); h.Type = ParseType(ref r); hasType = true; }
                else if (r.ValueTextEquals("id"u8)) { r.Read(); h.Id = r.GetInt64(); hasId = true; }
                else if (r.ValueTextEquals("svc"u8)) { r.Read(); h.Service = r.GetString(); }
                else if (r.ValueTextEquals("m"u8)) { r.Read(); h.Method = r.GetString(); }
                else if (r.ValueTextEquals("s"u8)) { r.Read(); h.Status = ParseStatus(ref r); }
                else if (r.ValueTextEquals("e"u8)) { r.Read(); h.Error = ParseError(ref r); }
                else { r.Read(); r.Skip(); } // unknown fields are ignored (§5.1)
            }
        }
        catch (JsonException ex) { throw Malformed(ex.Message, ex); }
        catch (InvalidOperationException ex) { throw Malformed(ex.Message, ex); }

        if (h.Version != ProtocolVersion)
            throw new BinderyProtocolException(BinderyErrorCodes.ProtocolVersion, $"unsupported protocol version {h.Version}");
        if (!hasType || !hasId) throw Malformed("missing 't' or 'id'");
        return h;
    }

    public readonly ReadOnlySpan<byte> Payload(ReadOnlySpan<byte> message) =>
        HasPayload ? message.Slice(PayloadStart, PayloadLength) : default;

    private static MessageType ParseType(ref Utf8JsonReader r) =>
        r.ValueTextEquals("req"u8) ? MessageType.Request :
        r.ValueTextEquals("res"u8) ? MessageType.Response :
        r.ValueTextEquals("cancel"u8) ? MessageType.Cancel :
        r.ValueTextEquals("evt"u8) ? MessageType.Event :
        r.ValueTextEquals("end"u8) ? MessageType.End :
        throw Malformed($"unknown message type '{r.GetString()}'");

    private static ResponseStatus ParseStatus(ref Utf8JsonReader r) =>
        r.ValueTextEquals("ok"u8) ? ResponseStatus.Ok :
        r.ValueTextEquals("error"u8) ? ResponseStatus.Error :
        r.ValueTextEquals("notImplemented"u8) ? ResponseStatus.NotImplemented :
        r.ValueTextEquals("cancelled"u8) ? ResponseStatus.Cancelled :
        r.ValueTextEquals("protocolError"u8) ? ResponseStatus.ProtocolError :
        throw Malformed($"unknown status '{r.GetString()}'");

    private static ErrorInfo ParseError(ref Utf8JsonReader r)
    {
        if (r.TokenType != JsonTokenType.StartObject) throw Malformed("'e' is not an object");
        string code = NativeServiceException.UnhandledCode, message = "";
        var details = new Dictionary<string, string>();
        while (r.Read() && r.TokenType == JsonTokenType.PropertyName)
        {
            if (r.ValueTextEquals("code"u8)) { r.Read(); code = r.GetString() ?? code; }
            else if (r.ValueTextEquals("message"u8)) { r.Read(); message = r.GetString() ?? ""; }
            else if (r.ValueTextEquals("details"u8))
            {
                r.Read();
                if (r.TokenType == JsonTokenType.StartObject)
                    while (r.Read() && r.TokenType == JsonTokenType.PropertyName)
                    {
                        string key = r.GetString()!;
                        r.Read();
                        details[key] = r.TokenType == JsonTokenType.String ? r.GetString()! : JsonValueText(ref r);
                    }
                else r.Skip();
            }
            else { r.Read(); r.Skip(); }
        }
        return new ErrorInfo(code, message, details);
    }

    private static string JsonValueText(ref Utf8JsonReader r)
    {
        using var doc = JsonDocument.ParseValue(ref r);
        return doc.RootElement.GetRawText();
    }

    internal static BinderyProtocolException Malformed(string message, Exception? inner = null) =>
        new(BinderyErrorCodes.MalformedMessage, message, inner);
}

/// <summary>Writes envelopes. Field order is fixed: v, t, id, svc, m, s, e, p.</summary>
internal static class EnvelopeWriter
{
    [ThreadStatic] private static ArrayBufferWriter<byte>? t_buffer;
    [ThreadStatic] private static Utf8JsonWriter? t_writer;

    private static Utf8JsonWriter Begin(out ArrayBufferWriter<byte> buffer)
    {
        buffer = t_buffer ??= new ArrayBufferWriter<byte>(1024);
        buffer.ResetWrittenCount();
        var w = t_writer ??= new Utf8JsonWriter(buffer, new JsonWriterOptions { SkipValidation = false });
        w.Reset(buffer);
        return w;
    }

    private static byte[] End(Utf8JsonWriter w, ArrayBufferWriter<byte> buffer)
    {
        w.WriteEndObject();
        w.Flush();
        return buffer.WrittenSpan.ToArray();
    }

    private static Utf8JsonWriter Header(string type, long id, out ArrayBufferWriter<byte> buffer)
    {
        var w = Begin(out buffer);
        w.WriteStartObject();
        w.WriteNumber("v"u8, EnvelopeHeader.ProtocolVersion);
        w.WriteString("t"u8, type);
        w.WriteNumber("id"u8, id);
        return w;
    }

    public static byte[] Request(long id, string service, string method, PayloadWriter? payload)
    {
        var w = Header("req", id, out var buffer);
        w.WriteString("svc"u8, service);
        w.WriteString("m"u8, method);
        w.WritePropertyName("p"u8);
        if (payload is null) { w.WriteStartObject(); w.WriteEndObject(); }
        else payload(w);
        return End(w, buffer);
    }

    public static byte[] Cancel(long id)
    {
        var w = Header("cancel", id, out var buffer);
        return End(w, buffer);
    }

    public static byte[] Ok(long id, PayloadWriter? payload) => Response(id, "ok", null, payload);

    public static byte[] Status(long id, string status, ErrorInfo? error = null) => Response(id, status, error, null);

    public static byte[] Event(long id, PayloadWriter payload)
    {
        var w = Header("evt", id, out var buffer);
        w.WritePropertyName("p"u8);
        payload(w);
        return End(w, buffer);
    }

    public static byte[] End(long id, string status, ErrorInfo? error = null)
    {
        var w = Header("end", id, out var buffer);
        w.WriteString("s"u8, status);
        if (error is { } e) WriteError(w, e);
        return End(w, buffer);
    }

    private static byte[] Response(long id, string status, ErrorInfo? error, PayloadWriter? payload)
    {
        var w = Header("res", id, out var buffer);
        w.WriteString("s"u8, status);
        if (error is { } e) WriteError(w, e);
        if (payload is not null)
        {
            w.WritePropertyName("p"u8);
            payload(w);
        }
        return End(w, buffer);
    }

    private static void WriteError(Utf8JsonWriter w, ErrorInfo e)
    {
        w.WriteStartObject("e"u8);
        w.WriteString("code"u8, e.Code);
        w.WriteString("message"u8, e.Message);
        w.WriteStartObject("details"u8);
        foreach (var (k, v) in e.Details) w.WriteString(k, v);
        w.WriteEndObject();
        w.WriteEndObject();
    }
}
