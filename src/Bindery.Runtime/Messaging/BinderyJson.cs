using System.ComponentModel;
using System.Globalization;
using System.Text.Json;

namespace Bindery.Runtime;

/// <summary>
/// Value codecs shared by generated code. The wire format is fixed by §5.4 of the design and is
/// identical in C#, Swift and Kotlin.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class BinderyJson
{
    private const string DateTimeFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";
    private const string DateTimeOffsetFormat = "yyyy-MM-dd'T'HH:mm:ss.fffzzz";

    public static BinderyProtocolException CodecError(string message, Exception? inner = null) =>
        new(BinderyErrorCodes.Codec, message, inner);

    // float / double: NaN and infinities have no JSON representation.
    public static void WriteDouble(Utf8JsonWriter w, double value)
    {
        if (!double.IsFinite(value)) throw CodecError($"{value} cannot be represented in JSON");
        w.WriteNumberValue(value);
    }

    public static void WriteSingle(Utf8JsonWriter w, float value)
    {
        if (!float.IsFinite(value)) throw CodecError($"{value} cannot be represented in JSON");
        w.WriteNumberValue(value);
    }

    // decimal: invariant-culture string.
    public static void WriteDecimal(Utf8JsonWriter w, decimal value) =>
        w.WriteStringValue(value.ToString(CultureInfo.InvariantCulture));

    public static decimal ReadDecimal(ref Utf8JsonReader r)
    {
        string? s = r.TokenType == JsonTokenType.String ? r.GetString() : throw CodecError("decimal must be a string");
        try { return decimal.Parse(s!, NumberStyles.Float, CultureInfo.InvariantCulture); }
        catch (Exception ex) when (ex is FormatException or OverflowException)
        {
            throw CodecError($"'{s}' is not a valid decimal", ex);
        }
    }

    // DateTime: RFC 3339 in UTC with 'Z'; Local is converted, Unspecified is treated as UTC.
    public static void WriteDateTime(Utf8JsonWriter w, DateTime value)
    {
        var utc = value.Kind switch
        {
            DateTimeKind.Local => value.ToUniversalTime(),
            DateTimeKind.Unspecified => DateTime.SpecifyKind(value, DateTimeKind.Utc),
            _ => value,
        };
        w.WriteStringValue(utc.ToString(DateTimeFormat, CultureInfo.InvariantCulture));
    }

    public static DateTime ReadDateTime(ref Utf8JsonReader r)
    {
        string s = r.GetString() ?? throw CodecError("date must be a string");
        if (!DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dto))
            throw CodecError($"'{s}' is not an RFC 3339 date");
        return dto.UtcDateTime;
    }

    public static void WriteDateTimeOffset(Utf8JsonWriter w, DateTimeOffset value) =>
        w.WriteStringValue(value.ToString(DateTimeOffsetFormat, CultureInfo.InvariantCulture));

    public static DateTimeOffset ReadDateTimeOffset(ref Utf8JsonReader r)
    {
        string s = r.GetString() ?? throw CodecError("date must be a string");
        if (!DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dto))
            throw CodecError($"'{s}' is not an RFC 3339 date");
        return dto;
    }

    // Guid: 36 lower-case characters.
    public static void WriteGuid(Utf8JsonWriter w, Guid value) => w.WriteStringValue(value.ToString("D"));

    public static Guid ReadGuid(ref Utf8JsonReader r) =>
        Guid.TryParse(r.GetString(), out var g) ? g : throw CodecError("invalid GUID");

    // byte[]: standard Base64.
    public static void WriteBytes(Utf8JsonWriter w, byte[] value) => w.WriteBase64StringValue(value);

    public static byte[] ReadBytes(ref Utf8JsonReader r) =>
        r.TryGetBytesFromBase64(out var bytes) ? bytes : throw CodecError("invalid Base64");

    public static string ReadString(ref Utf8JsonReader r) =>
        r.TokenType == JsonTokenType.String ? r.GetString()! : throw CodecError($"expected a string, found {r.TokenType}");

    public static bool ReadBoolean(ref Utf8JsonReader r) =>
        r.TokenType is JsonTokenType.True or JsonTokenType.False ? r.GetBoolean() : throw CodecError($"expected a boolean, found {r.TokenType}");

    public static int ReadInt32(ref Utf8JsonReader r) =>
        r.TokenType == JsonTokenType.Number && r.TryGetInt32(out int v) ? v : throw CodecError("expected a 32-bit integer");

    public static long ReadInt64(ref Utf8JsonReader r) =>
        r.TokenType == JsonTokenType.Number && r.TryGetInt64(out long v) ? v : throw CodecError("expected a 64-bit integer");

    public static double ReadDouble(ref Utf8JsonReader r) =>
        r.TokenType == JsonTokenType.Number ? r.GetDouble() : throw CodecError("expected a number");

    public static float ReadSingle(ref Utf8JsonReader r) =>
        r.TokenType == JsonTokenType.Number ? r.GetSingle() : throw CodecError("expected a number");

    /// <summary>Advances to the next token, failing on truncated input.</summary>
    public static void Next(ref Utf8JsonReader r)
    {
        if (!r.Read()) throw CodecError("unexpected end of payload");
    }

    public static void Expect(ref Utf8JsonReader r, JsonTokenType type)
    {
        if (r.TokenType != type) throw CodecError($"expected {type}, found {r.TokenType}");
    }

    public static Exception MissingProperty(string type, string property) =>
        CodecError($"{type}: missing required property '{property}'");

    public static Exception UnknownEnum(string type, string? value) =>
        CodecError($"'{value}' is not a member of {type}");

    public static List<T> ReadList<T>(ref Utf8JsonReader r, PayloadReader<T> item)
    {
        Expect(ref r, JsonTokenType.StartArray);
        var list = new List<T>();
        while (true)
        {
            Next(ref r);
            if (r.TokenType == JsonTokenType.EndArray) return list;
            list.Add(item(ref r));
        }
    }

    public static Dictionary<string, T> ReadDictionary<T>(ref Utf8JsonReader r, PayloadReader<T> item)
    {
        Expect(ref r, JsonTokenType.StartObject);
        var map = new Dictionary<string, T>();
        while (true)
        {
            Next(ref r);
            if (r.TokenType == JsonTokenType.EndObject) return map;
            string key = r.GetString()!;
            Next(ref r);
            map[key] = item(ref r);
        }
    }

    public static void WriteList<T>(Utf8JsonWriter w, IEnumerable<T> items, Action<Utf8JsonWriter, T> item)
    {
        w.WriteStartArray();
        foreach (var x in items) item(w, x);
        w.WriteEndArray();
    }

    public static void WriteDictionary<T>(Utf8JsonWriter w, IEnumerable<KeyValuePair<string, T>> items, Action<Utf8JsonWriter, T> item)
    {
        w.WriteStartObject();
        foreach (var (k, v) in items)
        {
            w.WritePropertyName(k);
            item(w, v);
        }
        w.WriteEndObject();
    }
}
