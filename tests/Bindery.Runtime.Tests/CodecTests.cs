using System.Buffers;
using System.Text;
using System.Text.Json;

namespace Bindery.Runtime.Tests;

public class CodecTests
{
    private static string Write(Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var w = new Utf8JsonWriter(buffer)) write(w);
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static T Read<T>(string json, PayloadReader<T> read)
    {
        var r = new Utf8JsonReader(Encoding.UTF8.GetBytes(json));
        BinderyJson.Next(ref r);
        return read(ref r);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-12.340")]
    [InlineData("79228162514264337593543950335")]
    [InlineData("0.0000000000000000000000000001")]
    public void DecimalIsAnExactInvariantString(string value)
    {
        decimal d = decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
        string json = Write(w => BinderyJson.WriteDecimal(w, d));
        Assert.Equal($"\"{value}\"", json);
        Assert.Equal(d, Read(json, BinderyJson.ReadDecimal));
    }

    [Fact]
    public void DecimalAsNumberIsACodecError()
    {
        var ex = Assert.Throws<BinderyProtocolException>(() => Read("1.5", BinderyJson.ReadDecimal));
        Assert.Equal(BinderyErrorCodes.Codec, ex.Code);
    }

    [Fact]
    public void DateTimeIsUtcWithMilliseconds()
    {
        var local = new DateTime(2026, 3, 29, 1, 30, 15, 250, DateTimeKind.Local);
        string json = Write(w => BinderyJson.WriteDateTime(w, local));
        Assert.EndsWith("Z\"", json);
        var back = Read(json, BinderyJson.ReadDateTime);
        Assert.Equal(DateTimeKind.Utc, back.Kind);
        Assert.Equal(local.ToUniversalTime(), back);

        var unspecified = new DateTime(2026, 1, 1, 12, 0, 0);
        Assert.Equal("\"2026-01-01T12:00:00.000Z\"", Write(w => BinderyJson.WriteDateTime(w, unspecified)));
    }

    [Fact]
    public void DateTimeOffsetKeepsTheOffset()
    {
        var value = new DateTimeOffset(2026, 7, 1, 8, 30, 0, 456, TimeSpan.FromMinutes(-150));
        var back = Read(Write(w => BinderyJson.WriteDateTimeOffset(w, value)), BinderyJson.ReadDateTimeOffset);
        Assert.Equal(value, back);
        Assert.Equal(value.Offset, back.Offset);
    }

    [Fact]
    public void GuidAndBytesRoundTrip()
    {
        var g = Guid.NewGuid();
        Assert.Equal(g, Read(Write(w => BinderyJson.WriteGuid(w, g)), BinderyJson.ReadGuid));
        byte[] blob = [0, 1, 2, 254, 255];
        Assert.Equal(blob, Read(Write(w => BinderyJson.WriteBytes(w, blob)), BinderyJson.ReadBytes));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void NonFiniteDoublesAreRejected(double value)
    {
        var ex = Assert.Throws<BinderyProtocolException>(() => Write(w => BinderyJson.WriteDouble(w, value)));
        Assert.Equal(BinderyErrorCodes.Codec, ex.Code);
    }

    [Fact]
    public void FloatsRoundTripExactly()
    {
        Assert.Equal(Math.PI, Read(Write(w => BinderyJson.WriteDouble(w, Math.PI)), BinderyJson.ReadDouble));
        Assert.Equal(0.1f, Read(Write(w => BinderyJson.WriteSingle(w, 0.1f)), BinderyJson.ReadSingle));
    }

    [Fact]
    public void ListsAndDictionariesRoundTrip()
    {
        string json = Write(w => BinderyJson.WriteDictionary(w, new Dictionary<string, List<int>> { ["a"] = [1, 2], ["b"] = [] },
            (w, list) => BinderyJson.WriteList(w, list, (w, i) => w.WriteNumberValue(i))));
        var back = Read(json, (ref Utf8JsonReader r) => BinderyJson.ReadDictionary(ref r, (ref Utf8JsonReader r) => BinderyJson.ReadList(ref r, BinderyJson.ReadInt32)));
        Assert.Equal([1, 2], back["a"]);
        Assert.Empty(back["b"]);
    }
}
