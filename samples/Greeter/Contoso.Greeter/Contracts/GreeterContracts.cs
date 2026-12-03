using Bindery;

namespace Contoso.Greeter;

/// <summary>Implemented in Swift (native/apple/Handlers) and Kotlin (native/android).</summary>
[NativeService("greeter")]
public interface IGreeterService
{
    Task<Greeting> GreetAsync(GreetingRequest request, CancellationToken cancellationToken = default);

    Task<int> AddAsync(int a, int b);

    /// <summary>The handler throws a typed BinderyError with this code.</summary>
    Task FailAsync(string code, string message);

    /// <summary>Left as the scaffolded stub on purpose.</summary>
    Task<string> NotImplementedYetAsync();

    /// <summary>Returns its argument: exercises every type of the MVP table across the boundary.</summary>
    Task<AllTypes> EchoAsync(AllTypes value);
}

public enum Mood { Neutral, Happy, Grumpy }

public sealed record GreetingRequest(string Name, string? Locale, Mood Mood);

public sealed record Greeting(string Text, DateTime CreatedAt, int Length);

public sealed record Nested(string Label, decimal? Value);

public sealed record AllTypes(
    bool Flag,
    string Text,
    int Int32,
    long Int64,
    float Single,
    double Double,
    decimal Amount,
    Mood Mood,
    int? MaybeInt,
    string? MaybeText,
    int[] Numbers,
    List<string> Words,
    IReadOnlyList<Nested> Items,
    Dictionary<string, decimal> Prices,
    byte[] Blob,
    DateTime When,
    DateTimeOffset WhenOffset,
    Guid Id,
    Nested Child,
    Nested? MaybeChild,
    Dictionary<string, List<Guid?>> Deep);
