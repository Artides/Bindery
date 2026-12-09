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

    // ---- events

    /// <summary>Yields 0..count-1.</summary>
    IAsyncEnumerable<int> CountAsync(int count, CancellationToken cancellationToken);

    /// <summary>Yields 0..failAfter-1, then fails with code "streamFailed".</summary>
    IAsyncEnumerable<int> FailingCountAsync(int failAfter, CancellationToken cancellationToken);

    /// <summary>Never ends: yields a tick every <paramref name="intervalMs"/> until cancelled.</summary>
    IAsyncEnumerable<int> TickAsync(int intervalMs, CancellationToken cancellationToken);

    // ---- cancellation

    /// <summary>Waits until the call is cancelled (or a minute passes).</summary>
    Task WaitForCancellationAsync(CancellationToken cancellationToken = default);

    /// <summary>How many times the Swift side observed a cancellation.</summary>
    Task<CancellationReport> CancellationReportAsync();

    // ---- reverse services: the handler calls IGreeterHost while serving the request

    Task<string> GreetCurrentUserAsync(CancellationToken cancellationToken = default);

    /// <summary>Asks the host to validate the value, then doubles it; the host's typed error comes back through Swift.</summary>
    Task<int> CheckedDoubleAsync(int value);

    // ---- synchronous methods: the handler is a plain function that runs on the calling thread

    int AddNow(int a, int b);

    /// <summary>The handler throws a typed BinderyError with this code.</summary>
    void FailNow(string code, string message);

    /// <summary>True only when the caller is on the main thread.</summary>
    bool IsOnMainThreadNow();

    /// <summary>Always true: from another thread the caller waits for the main thread.</summary>
    [MainThread]
    bool IsOnMainThreadSynchronized();

    // ---- threading and UI context

    [MainThread]
    Task<bool> IsOnMainThreadAsync();

    [MainThread]
    Task<NativeView> CreatePanelAsync(CancellationToken cancellationToken = default);

    Task<bool> IsOnMainThreadUnannotatedAsync();

    /// <summary>Presents a view controller titled <paramref name="title"/> through the context, then dismisses it.</summary>
    [MainThread]
    Task<string> PresentAndDismissAsync(string title);

    /// <summary>Android: starts an activity of the module for a result through the context; it returns "echo:" + value.</summary>
    Task<string> ActivityResultAsync(string value);

    /// <summary>Android: requests runtime permissions through the context.</summary>
    Task<Dictionary<string, bool>> RequestPermissionsAsync(List<string> permissions);

    // ---- lifecycle

    /// <summary>The last URL delivered to the handler through BinderyLifecycle.</summary>
    Task<string?> LastOpenedUrlAsync();

    // ---- native dependencies (M3): a dynamic and a static vendor XCFramework, a Swift package

    /// <summary>Records <paramref name="eventName"/> with ContosoAnalytics (dynamic XCFramework); returns the events recorded so far.</summary>
    Task<int> TrackAsync(string eventName);

    /// <summary>32-bit FNV-1a computed by ContosoCrypto (static XCFramework).</summary>
    Task<long> ChecksumAsync(byte[] data);

    /// <summary>Computed with swift-numerics' RealModule (Swift Package Manager).</summary>
    Task<double> HypotenuseAsync(double a, double b);

    Task<VendorVersions> VendorVersionsAsync();

    /// <summary>Markdown rendered to plain text: Markwon on Android (a Maven artifact with AndroidX dependencies), Foundation on iOS.</summary>
    Task<string> RenderMarkdownAsync(string markdown);
}

public sealed record VendorVersions(string Analytics, string Crypto);

public sealed record CancellationReport(int HandlersCancelled, int StreamsStopped);

/// <summary>Implemented in C# by the host app, called from Swift and Kotlin.</summary>
[ManagedService("host")]
public interface IGreeterHost
{
    Task<string> GetUserNameAsync(CancellationToken cancellationToken);

    /// <summary>Throws NativeServiceException("negative") for negative values.</summary>
    Task<int> ValidateAsync(int value);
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
