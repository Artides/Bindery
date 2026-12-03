using System.Text.Json;
using System.Text.Json.Serialization;

namespace Bindery.Engine.Config;

/// <summary><c>bindery.json</c>, next to the integration project (§6.1). Versioned.</summary>
public sealed class BinderyConfig
{
    public const string FileName = "bindery.json";

    [JsonPropertyName("$schema")] public string? Schema { get; set; }
    public ModuleSection Module { get; set; } = new();
    public IosSection Ios { get; set; } = new();
    public AndroidSection Android { get; set; } = new();

    public sealed class ModuleSection
    {
        /// <summary>Service ID prefix; default: PackageId in lower case.</summary>
        public string? Prefix { get; set; }
        /// <summary>Swift module / framework / Gradle module name; default derived from PackageId.</summary>
        public string? Name { get; set; }
    }

    public sealed class IosSection
    {
        public string MinimumVersion { get; set; } = "15.0";
        /// <summary><c>dynamic</c> (default, D3) or <c>static</c> (M5).</summary>
        public string Linkage { get; set; } = "dynamic";
        public List<AppleFramework> Frameworks { get; set; } = [];
        public List<SwiftPackage> SwiftPackages { get; set; } = [];
    }

    public sealed class AppleFramework
    {
        /// <summary>Path relative to <c>native/apple</c>, e.g. <c>Frameworks/Foo.xcframework</c>.</summary>
        public string Path { get; set; } = "";
        public bool Redistribute { get; set; } = true;
    }

    public sealed class SwiftPackage
    {
        public string Url { get; set; } = "";
        public string Version { get; set; } = "";
        public List<string> Products { get; set; } = [];
    }

    public sealed class AndroidSection
    {
        public int MinSdk { get; set; } = 28;
        public List<MavenDependency> Dependencies { get; set; } = [];
        public List<LocalLibrary> Libraries { get; set; } = [];
        public List<MavenRepository> Repositories { get; set; } = [];
        /// <summary>Manual overrides: Maven coordinate (group:artifact) → NuGet package id[/version], or "ignore".</summary>
        public Dictionary<string, string> PackageMappings { get; set; } = [];
    }

    public sealed class MavenDependency
    {
        /// <summary><c>group:artifact:version</c>.</summary>
        public string Coordinate { get; set; } = "";
        public string? Repository { get; set; }
        public bool Redistribute { get; set; } = true;
    }

    public sealed class LocalLibrary
    {
        /// <summary>Path relative to <c>native/android</c>, e.g. <c>libs/foo.aar</c>.</summary>
        public string Path { get; set; } = "";
        public bool Redistribute { get; set; } = true;
    }

    public sealed class MavenRepository
    {
        public string Name { get; set; } = "";
        public string Url { get; set; } = "";
        /// <summary>Gradle property prefix for credentials (<c>{name}Username</c>, <c>{name}Password</c>).</summary>
        public bool Authenticated { get; set; }
    }

    private static readonly JsonSerializerOptions s_options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static BinderyConfig Load(string projectDir)
    {
        string path = System.IO.Path.Combine(projectDir, FileName);
        if (!File.Exists(path)) return new BinderyConfig();
        try
        {
            return JsonSerializer.Deserialize<BinderyConfig>(File.ReadAllText(path), s_options) ?? new BinderyConfig();
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{path}: {ex.Message}", ex);
        }
    }

    public string ToJson() => JsonSerializer.Serialize(this, s_options) + "\n";

    public void Save(string projectDir) => File.WriteAllText(System.IO.Path.Combine(projectDir, FileName), ToJson());
}
