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
    public static void WriteDouble(Utf8JsonWriter writer, double value)
    {
        if (!double.IsFinite(value)) throw CodecError($"{value} cannot be represented in JSON");
        writer.WriteNumberValue(value);
    }

    public static void WriteSingle(Utf8JsonWriter writer, float value)
    {
        if (!float.IsFinite(value)) throw CodecError($"{value} cannot be represented in JSON");
        writer.WriteNumberValue(value);
    }

    // decimal: invariant-culture string.
    public static void WriteDecimal(Utf8JsonWriter writer, decimal value) =>
        writer.WriteStringValue(value.ToString(CultureInfo.InvariantCulture));

    public static decimal ReadDecimal(ref Utf8JsonReader reader)
    {
        string? valueText = reader.TokenType == JsonTokenType.String ? reader.GetString() : throw CodecError("decimal must be a string");
        try { return decimal.Parse(valueText!, NumberStyles.Float, CultureInfo.InvariantCulture); }
        catch (Exception ex) when (ex is FormatException or OverflowException)
        {
            throw CodecError($"'{valueText}' is not a valid decimal", ex);
        }
    }

    // DateTime: RFC 3339 in UTC with 'Z'; Local is converted, Unspecified is treated as UTC.
    public static void WriteDateTime(Utf8JsonWriter writer, DateTime value)
    {
        var utc = value.Kind switch
        {
            DateTimeKind.Local => value.ToUniversalTime(),
            DateTimeKind.Unspecified => DateTime.SpecifyKind(value, DateTimeKind.Utc),
            _ => value,
        };
        writer.WriteStringValue(utc.ToString(DateTimeFormat, CultureInfo.InvariantCulture));
    }

    public static DateTime ReadDateTime(ref Utf8JsonReader reader)
    {
        string valueText = reader.GetString() ?? throw CodecError("date must be a string");
        if (!DateTimeOffset.TryParse(valueText, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsedDate))
            throw CodecError($"'{valueText}' is not an RFC 3339 date");
        return parsedDate.UtcDateTime;
    }

    public static void WriteDateTimeOffset(Utf8JsonWriter writer, DateTimeOffset value) =>
        writer.WriteStringValue(value.ToString(DateTimeOffsetFormat, CultureInfo.InvariantCulture));

    public static DateTimeOffset ReadDateTimeOffset(ref Utf8JsonReader reader)
    {
        string valueText = reader.GetString() ?? throw CodecError("date must be a string");
        if (!DateTimeOffset.TryParse(valueText, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsedDate))
            throw CodecError($"'{valueText}' is not an RFC 3339 date");
        return parsedDate;
    }

    // Guid: 36 lower-case characters.
    public static void WriteGuid(Utf8JsonWriter writer, Guid value) => writer.WriteStringValue(value.ToString("D"));

    public static Guid ReadGuid(ref Utf8JsonReader reader) =>
        Guid.TryParse(reader.GetString(), out var guid) ? guid : throw CodecError("invalid GUID");

    // byte[]: standard Base64.
    public static void WriteBytes(Utf8JsonWriter writer, byte[] value) => writer.WriteBase64StringValue(value);

    public static byte[] ReadBytes(ref Utf8JsonReader reader) =>
        reader.TryGetBytesFromBase64(out var bytes) ? bytes : throw CodecError("invalid Base64");

    public static string ReadString(ref Utf8JsonReader reader) =>
        reader.TokenType == JsonTokenType.String ? reader.GetString()! : throw CodecError($"expected a string, found {reader.TokenType}");

    public static bool ReadBoolean(ref Utf8JsonReader reader) =>
        reader.TokenType is JsonTokenType.True or JsonTokenType.False ? reader.GetBoolean() : throw CodecError($"expected a boolean, found {reader.TokenType}");

    public static int ReadInt32(ref Utf8JsonReader reader) =>
        reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int v) ? v : throw CodecError("expected a 32-bit integer");

    public static long ReadInt64(ref Utf8JsonReader reader) =>
        reader.TokenType == JsonTokenType.Number && reader.TryGetInt64(out long v) ? v : throw CodecError("expected a 64-bit integer");

    public static double ReadDouble(ref Utf8JsonReader reader) =>
        reader.TokenType == JsonTokenType.Number ? reader.GetDouble() : throw CodecError("expected a number");

    public static float ReadSingle(ref Utf8JsonReader reader) =>
        reader.TokenType == JsonTokenType.Number ? reader.GetSingle() : throw CodecError("expected a number");

    /// <summary>Advances to the next token, failing on truncated input.</summary>
    public static void Next(ref Utf8JsonReader reader)
    {
        if (!reader.Read()) throw CodecError("unexpected end of payload");
    }

    public static void Expect(ref Utf8JsonReader reader, JsonTokenType type)
    {
        if (reader.TokenType != type) throw CodecError($"expected {type}, found {reader.TokenType}");
    }

    public static Exception MissingProperty(string type, string property) =>
        CodecError($"{type}: missing required property '{property}'");

    public static Exception UnknownEnum(string type, string? value) =>
        CodecError($"'{value}' is not a member of {type}");

    public static List<T> ReadList<T>(ref Utf8JsonReader reader, PayloadReader<T> readItem)
    {
        Expect(ref reader, JsonTokenType.StartArray);
        var list = new List<T>();
        while (true)
        {
            Next(ref reader);
            if (reader.TokenType == JsonTokenType.EndArray) return list;
            list.Add(readItem(ref reader));
        }
    }

    public static Dictionary<string, T> ReadDictionary<T>(ref Utf8JsonReader reader, PayloadReader<T> readItem)
    {
        Expect(ref reader, JsonTokenType.StartObject);
        var map = new Dictionary<string, T>();
        while (true)
        {
            Next(ref reader);
            if (reader.TokenType == JsonTokenType.EndObject) return map;
            string key = reader.GetString()!;
            Next(ref reader);
            map[key] = readItem(ref reader);
        }
    }

    public static void WriteList<T>(Utf8JsonWriter writer, IEnumerable<T> items, Action<Utf8JsonWriter, T> writeItem)
    {
        writer.WriteStartArray();
        foreach (var item in items) writeItem(writer, item);
        writer.WriteEndArray();
    }

    public static void WriteDictionary<T>(Utf8JsonWriter writer, IEnumerable<KeyValuePair<string, T>> items, Action<Utf8JsonWriter, T> writeItem)
    {
        writer.WriteStartObject();
        foreach (var (key, value) in items)
        {
            writer.WritePropertyName(key);
            writeItem(writer, value);
        }
        writer.WriteEndObject();
    }
}
