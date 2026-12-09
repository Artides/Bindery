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
    /// <summary>A synchronous call returned from the native core without its response.</summary>
    public const string SynchronousCallNotCompleted = "BND9008";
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
    public int PayloadOffsetBytes;
    public int PayloadLengthBytes;

    public readonly bool HasPayload => PayloadLengthBytes > 0;

    public static EnvelopeHeader Parse(ReadOnlySpan<byte> message)
    {
        var header = new EnvelopeHeader { Version = -1, PayloadOffsetBytes = -1 };
        bool hasType = false, hasId = false;
        try
        {
            var jsonReader = new Utf8JsonReader(message);
            if (!jsonReader.Read() || jsonReader.TokenType != JsonTokenType.StartObject) throw Malformed("message is not a JSON object");
            while (jsonReader.Read() && jsonReader.TokenType == JsonTokenType.PropertyName)
            {
                if (jsonReader.ValueTextEquals("p"u8))
                {
                    jsonReader.Read();
                    int payloadOffsetBytes = (int)jsonReader.TokenStartIndex;
                    jsonReader.Skip();
                    header.PayloadOffsetBytes = payloadOffsetBytes;
                    header.PayloadLengthBytes = (int)jsonReader.BytesConsumed - payloadOffsetBytes;
                    continue;
                }
                if (jsonReader.ValueTextEquals("v"u8)) { jsonReader.Read(); header.Version = jsonReader.GetInt32(); }
                else if (jsonReader.ValueTextEquals("t"u8)) { jsonReader.Read(); header.Type = ParseType(ref jsonReader); hasType = true; }
                else if (jsonReader.ValueTextEquals("id"u8)) { jsonReader.Read(); header.Id = jsonReader.GetInt64(); hasId = true; }
                else if (jsonReader.ValueTextEquals("svc"u8)) { jsonReader.Read(); header.Service = jsonReader.GetString(); }
                else if (jsonReader.ValueTextEquals("m"u8)) { jsonReader.Read(); header.Method = jsonReader.GetString(); }
                else if (jsonReader.ValueTextEquals("s"u8)) { jsonReader.Read(); header.Status = ParseStatus(ref jsonReader); }
                else if (jsonReader.ValueTextEquals("e"u8)) { jsonReader.Read(); header.Error = ParseError(ref jsonReader); }
                else { jsonReader.Read(); jsonReader.Skip(); } // unknown fields are ignored (§5.1)
            }
        }
        catch (JsonException ex) { throw Malformed(ex.Message, ex); }
        catch (InvalidOperationException ex) { throw Malformed(ex.Message, ex); }

        if (header.Version != ProtocolVersion)
            throw new BinderyProtocolException(BinderyErrorCodes.ProtocolVersion, $"unsupported protocol version {header.Version}");
        if (!hasType || !hasId) throw Malformed("missing 't' or 'id'");
        return header;
    }

    public readonly ReadOnlySpan<byte> Payload(ReadOnlySpan<byte> message) =>
        HasPayload ? message.Slice(PayloadOffsetBytes, PayloadLengthBytes) : default;

    private static MessageType ParseType(ref Utf8JsonReader jsonReader) =>
        jsonReader.ValueTextEquals("req"u8) ? MessageType.Request :
        jsonReader.ValueTextEquals("res"u8) ? MessageType.Response :
        jsonReader.ValueTextEquals("cancel"u8) ? MessageType.Cancel :
        jsonReader.ValueTextEquals("evt"u8) ? MessageType.Event :
        jsonReader.ValueTextEquals("end"u8) ? MessageType.End :
        throw Malformed($"unknown message type '{jsonReader.GetString()}'");

    private static ResponseStatus ParseStatus(ref Utf8JsonReader jsonReader) =>
        jsonReader.ValueTextEquals("ok"u8) ? ResponseStatus.Ok :
        jsonReader.ValueTextEquals("error"u8) ? ResponseStatus.Error :
        jsonReader.ValueTextEquals("notImplemented"u8) ? ResponseStatus.NotImplemented :
        jsonReader.ValueTextEquals("cancelled"u8) ? ResponseStatus.Cancelled :
        jsonReader.ValueTextEquals("protocolError"u8) ? ResponseStatus.ProtocolError :
        throw Malformed($"unknown status '{jsonReader.GetString()}'");

    private static ErrorInfo ParseError(ref Utf8JsonReader jsonReader)
    {
        if (jsonReader.TokenType != JsonTokenType.StartObject) throw Malformed("'e' is not an object");
        string code = NativeServiceException.UnhandledCode, message = "";
        var details = new Dictionary<string, string>();
        while (jsonReader.Read() && jsonReader.TokenType == JsonTokenType.PropertyName)
        {
            if (jsonReader.ValueTextEquals("code"u8)) { jsonReader.Read(); code = jsonReader.GetString() ?? code; }
            else if (jsonReader.ValueTextEquals("message"u8)) { jsonReader.Read(); message = jsonReader.GetString() ?? ""; }
            else if (jsonReader.ValueTextEquals("details"u8))
            {
                jsonReader.Read();
                if (jsonReader.TokenType == JsonTokenType.StartObject)
                    while (jsonReader.Read() && jsonReader.TokenType == JsonTokenType.PropertyName)
                    {
                        string key = jsonReader.GetString()!;
                        jsonReader.Read();
                        details[key] = jsonReader.TokenType == JsonTokenType.String ? jsonReader.GetString()! : JsonValueText(ref jsonReader);
                    }
                else jsonReader.Skip();
            }
            else { jsonReader.Read(); jsonReader.Skip(); }
        }
        return new ErrorInfo(code, message, details);
    }

    private static string JsonValueText(ref Utf8JsonReader jsonReader)
    {
        using var document = JsonDocument.ParseValue(ref jsonReader);
        return document.RootElement.GetRawText();
    }

    internal static BinderyProtocolException Malformed(string message, Exception? inner = null) =>
        new(BinderyErrorCodes.MalformedMessage, message, inner);
}

/// <summary>Writes envelopes. Field order is fixed: v, t, id, svc, m, s, e, p.</summary>
internal static class EnvelopeWriter
{
    [ThreadStatic] private static ArrayBufferWriter<byte>? t_buffer;
    [ThreadStatic] private static Utf8JsonWriter? t_writer;

    private static Utf8JsonWriter ResetWriter(out ArrayBufferWriter<byte> buffer)
    {
        buffer = t_buffer ??= new ArrayBufferWriter<byte>(1024);
        buffer.ResetWrittenCount();
        var jsonWriter = t_writer ??= new Utf8JsonWriter(buffer, new JsonWriterOptions { SkipValidation = false });
        jsonWriter.Reset(buffer);
        return jsonWriter;
    }

    private static byte[] FinishEnvelope(Utf8JsonWriter jsonWriter, ArrayBufferWriter<byte> buffer)
    {
        jsonWriter.WriteEndObject();
        jsonWriter.Flush();
        return buffer.WrittenSpan.ToArray();
    }

    private static Utf8JsonWriter WriteHeader(string type, long id, out ArrayBufferWriter<byte> buffer)
    {
        var jsonWriter = ResetWriter(out buffer);
        jsonWriter.WriteStartObject();
        jsonWriter.WriteNumber("v"u8, EnvelopeHeader.ProtocolVersion);
        jsonWriter.WriteString("t"u8, type);
        jsonWriter.WriteNumber("id"u8, id);
        return jsonWriter;
    }

    public static byte[] Request(long id, string service, string method, PayloadWriter? payload) =>
        Request("req", id, service, method, payload);

    /// <summary>A synchronous request: the receiver runs it on the calling thread and answers before <c>send</c> returns.</summary>
    public static byte[] Call(long id, string service, string method, PayloadWriter? payload) =>
        Request("call", id, service, method, payload);

    private static byte[] Request(string type, long id, string service, string method, PayloadWriter? payload)
    {
        var jsonWriter = WriteHeader(type, id, out var buffer);
        jsonWriter.WriteString("svc"u8, service);
        jsonWriter.WriteString("m"u8, method);
        jsonWriter.WritePropertyName("p"u8);
        if (payload is null) { jsonWriter.WriteStartObject(); jsonWriter.WriteEndObject(); }
        else payload(jsonWriter);
        return FinishEnvelope(jsonWriter, buffer);
    }

    public static byte[] Cancel(long id)
    {
        var jsonWriter = WriteHeader("cancel", id, out var buffer);
        return FinishEnvelope(jsonWriter, buffer);
    }

    public static byte[] Ok(long id, PayloadWriter? payload) => Response(id, "ok", null, payload);

    public static byte[] Status(long id, string status, ErrorInfo? error = null) => Response(id, status, error, null);

    public static byte[] Event(long id, PayloadWriter payload)
    {
        var jsonWriter = WriteHeader("evt", id, out var buffer);
        jsonWriter.WritePropertyName("p"u8);
        payload(jsonWriter);
        return FinishEnvelope(jsonWriter, buffer);
    }

    public static byte[] End(long id, string status, ErrorInfo? error = null)
    {
        var jsonWriter = WriteHeader("end", id, out var buffer);
        jsonWriter.WriteString("s"u8, status);
        if (error is { } errorInfo) WriteError(jsonWriter, errorInfo);
        return FinishEnvelope(jsonWriter, buffer);
    }

    private static byte[] Response(long id, string status, ErrorInfo? error, PayloadWriter? payload)
    {
        var jsonWriter = WriteHeader("res", id, out var buffer);
        jsonWriter.WriteString("s"u8, status);
        if (error is { } errorInfo) WriteError(jsonWriter, errorInfo);
        if (payload is not null)
        {
            jsonWriter.WritePropertyName("p"u8);
            payload(jsonWriter);
        }
        return FinishEnvelope(jsonWriter, buffer);
    }

    private static void WriteError(Utf8JsonWriter jsonWriter, ErrorInfo errorInfo)
    {
        jsonWriter.WriteStartObject("e"u8);
        jsonWriter.WriteString("code"u8, errorInfo.Code);
        jsonWriter.WriteString("message"u8, errorInfo.Message);
        jsonWriter.WriteStartObject("details"u8);
        foreach (var (detailKey, detailValue) in errorInfo.Details) jsonWriter.WriteString(detailKey, detailValue);
        jsonWriter.WriteEndObject();
        jsonWriter.WriteEndObject();
    }
}
