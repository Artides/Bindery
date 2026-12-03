namespace Bindery;

/// <summary>An error raised by a native handler (<c>BinderyError</c>) or by a managed service.</summary>
public class NativeServiceException : Exception
{
    public NativeServiceException(string code, string message, IReadOnlyDictionary<string, string>? details = null, Exception? inner = null)
        : base(message, inner)
    {
        Code = code;
        Details = details ?? new Dictionary<string, string>();
    }

    /// <summary>Stable error code chosen by the handler; <c>unhandled</c> for any other error.</summary>
    public string Code { get; }

    public IReadOnlyDictionary<string, string> Details { get; }

    public const string UnhandledCode = "unhandled";
}

/// <summary>The native side has no handler for the requested method.</summary>
public sealed class NativeMethodNotImplementedException(string serviceId, string methodId)
    : NotSupportedException($"Native method '{serviceId}.{methodId}' is not implemented.")
{
    public string ServiceId { get; } = serviceId;
    public string MethodId { get; } = methodId;
}

/// <summary>A malformed or incompatible message (BND9xxx).</summary>
public sealed class BinderyProtocolException(string code, string message, Exception? inner = null)
    : Exception($"{code}: {message}", inner)
{
    public string Code { get; } = code;
}
