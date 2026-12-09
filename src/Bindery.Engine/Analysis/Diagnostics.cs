namespace Bindery.Engine.Analysis;

public enum Severity { Error, Warning, Info }

public sealed record Diagnostic(string Code, Severity Severity, string Message, string? File = null, int Line = 0, int Column = 0)
{
    /// <summary>MSBuild canonical format, picked up by the Exec task as an error or warning.</summary>
    public override string ToString()
    {
        string level = Severity switch { Severity.Error => "error", Severity.Warning => "warning", _ => "message" };
        string origin = File is null ? "bindery" : Line > 0 ? $"{File}({Line},{Column})" : File;
        return $"{origin}: {level} {Code}: {Message}";
    }
}

/// <summary>Stable diagnostic codes: never reused (§4.6).</summary>
public static class Codes
{
    // BND1xxx — contract analysis
    public const string UnsupportedType = "BND1001";
    public const string InvalidContract = "BND1002";
    public const string SynchronousMethod = "BND1003";
    public const string CancellationTokenPosition = "BND1004";
    public const string DuplicateMethod = "BND1005";
    public const string InvalidDto = "BND1006";
    public const string InvalidParameter = "BND1007";
    public const string ManagedStream = "BND1008";
    public const string DuplicateService = "BND1009";
    public const string NonMethodMember = "BND1010";
    public const string InvalidName = "BND1011";
    public const string NullableDisabled = "BND1012";
    public const string FlagsEnum = "BND1013";
    public const string DuplicateTypeName = "BND1014";
    public const string CompilationError = "BND1015";
    public const string SynchronousCancellation = "BND1016";

    // BND2xxx — generators
    public const string GeneratorFailure = "BND2001";
    public const string RuntimeNotFound = "BND2002";
    public const string HandlerScaffolded = "BND2003";

    // BND3xxx — build and host
    public const string AppleHostRequired = "BND3001";
    public const string PartialPackage = "BND3002";

    // BND4xxx — dependencies and packaging
    public const string InvalidConfiguration = "BND4001";
    public const string SdkNotProvided = "BND4002";
    public const string MissingSimulatorSlice = "BND4003";
    public const string DuplicateNativeSdk = "BND4004";
    public const string MissingPrivacyManifest = "BND4005";
    public const string RedistributedBinary = "BND4006";
    public const string DependencyResolution = "BND4007";

    // BND5xxx — CLI and doctor
    public const string Usage = "BND5001";
    public const string XcodeMissing = "BND5002";
    public const string WorkloadMissing = "BND5003";
    public const string JdkMissing = "BND5004";
    public const string AndroidSdkMissing = "BND5005";
    public const string XcodeVersion = "BND5006";
    public const string BreakingChange = "BND5007";
    public const string GitUnavailable = "BND5008";
}

public sealed class DiagnosticBag
{
    private readonly List<Diagnostic> _items = [];
    public IReadOnlyList<Diagnostic> Items => _items;
    public bool HasErrors => _items.Any(d => d.Severity == Severity.Error);

    public void Add(Diagnostic d) => _items.Add(d);

    public void Error(string code, string message, Microsoft.CodeAnalysis.Location? location = null) =>
        Add(Create(code, Severity.Error, message, location));

    public void Warning(string code, string message, Microsoft.CodeAnalysis.Location? location = null) =>
        Add(Create(code, Severity.Warning, message, location));

    private static Diagnostic Create(string code, Severity severity, string message, Microsoft.CodeAnalysis.Location? location)
    {
        if (location is null || !location.IsInSource) return new Diagnostic(code, severity, message);
        var span = location.GetLineSpan();
        return new Diagnostic(code, severity, message, span.Path, span.StartLinePosition.Line + 1, span.StartLinePosition.Character + 1);
    }
}
