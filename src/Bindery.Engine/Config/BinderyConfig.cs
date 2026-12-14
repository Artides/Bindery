using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml;
using System.Xml.Serialization;
using Bindery.Engine.Util;

namespace Bindery.Engine.Config;

/// <summary>Configuration next to the integration project.</summary>
[XmlRoot("Bindery")]
public sealed class BinderyConfig
{
    public const string FileName = "Bindery.xml";
    public const string LegacyFileName = "bindery.json";
    [XmlIgnore, JsonPropertyName("$schema")] public string? Schema { get; set; }
    public ModuleSection Module { get; set; } = new();
    [XmlElement("IOS")] public IosSection Ios { get; set; } = new();
    public AndroidSection Android { get; set; } = new();

    public sealed class ModuleSection
    {
        /// <summary>Service ID prefix; default: PackageId in lower case.</summary>
        [XmlAttribute] public string? Prefix { get; set; }
        /// <summary>Swift module / framework / Gradle module name; default derived from PackageId.</summary>
        [XmlAttribute] public string? Name { get; set; }
    }

    public sealed class IosSection
    {
        [XmlAttribute] public string MinimumVersion { get; set; } = "15.0";
        /// <summary>Generated bridge linkage. Static settings from legacy files are preserved for migration.</summary>
        [XmlAttribute] public string Linkage { get; set; } = "dynamic";
        [XmlElement("XCFramework")] public List<AppleFramework> Frameworks { get; set; } = [];
        [XmlElement("SwiftPackage")] public List<SwiftPackage> SwiftPackages { get; set; } = [];
    }

    public sealed class AppleFramework
    {
        /// <summary>Path relative to the project directory.</summary>
        [XmlAttribute] public string Path { get; set; } = "";
        [XmlAttribute] public bool Redistribute { get; set; } = true;
    }

    public sealed class SwiftPackage
    {
        [XmlAttribute] public string Url { get; set; } = "";
        [XmlAttribute] public string Version { get; set; } = "";
        [XmlIgnore] public List<string> Products { get; set; } = [];
        [JsonIgnore, XmlElement("Product")]
        public SwiftProduct[]? ProductElements
        {
            get => Products.Select(name => new SwiftProduct { Name = name }).ToArray();
            set => Products = (value ?? []).Select(product => product.Name).ToList();
        }
    }

    public sealed class SwiftProduct
    {
        [XmlAttribute] public string Name { get; set; } = "";
    }

    public sealed class AndroidSection
    {
        [XmlAttribute] public int MinSdk { get; set; } = 28;
        [XmlElement("Maven")] public List<MavenDependency> Dependencies { get; set; } = [];
        [XmlElement("Library")] public List<LocalLibrary> Libraries { get; set; } = [];
        [XmlElement("Repository")] public List<MavenRepository> Repositories { get; set; } = [];
        /// <summary>Manual overrides: Maven coordinate (group:artifact) → NuGet package id[/version], "maven", or "ignore".</summary>
        [XmlIgnore] public Dictionary<string, string> PackageMappings { get; set; } = [];
        [JsonIgnore, XmlElement("PackageMapping")]
        public PackageMapping[]? MappingElements
        {
            get => PackageMappings.Select(pair => new PackageMapping { Maven = pair.Key, Use = pair.Value }).ToArray();
            set => PackageMappings = (value ?? []).ToDictionary(mapping => mapping.Maven, mapping => mapping.Use);
        }
    }

    public sealed class PackageMapping
    {
        [XmlAttribute] public string Maven { get; set; } = "";
        [XmlAttribute] public string Use { get; set; } = "";
    }

    public sealed class MavenDependency
    {
        /// <summary><c>group:artifact:version</c>.</summary>
        [XmlIgnore] public string Coordinate
        {
            get => $"{Group}:{Artifact}:{Version}";
            set
            {
                var parts = value.Split(':');
                if (parts.Length != 3) throw new InvalidDataException($"Invalid Maven coordinate '{value}'.");
                (Group, Artifact, Version) = (parts[0], parts[1], parts[2]);
            }
        }
        [JsonIgnore, XmlAttribute] public string Group { get; set; } = "";
        [JsonIgnore, XmlAttribute] public string Artifact { get; set; } = "";
        [JsonIgnore, XmlAttribute] public string Version { get; set; } = "";
        [XmlAttribute] public string? Repository { get; set; }
        [XmlAttribute] public bool Redistribute { get; set; } = true;
    }

    public sealed class LocalLibrary
    {
        /// <summary>Path relative to the project directory.</summary>
        [XmlAttribute] public string Path { get; set; } = "";
        [XmlAttribute] public bool Redistribute { get; set; } = true;
    }

    public sealed class MavenRepository
    {
        [XmlAttribute] public string Name { get; set; } = "";
        [XmlAttribute] public string Url { get; set; } = "";
        /// <summary>Gradle property prefix for credentials (<c>{name}Username</c>, <c>{name}Password</c>).</summary>
        [XmlAttribute] public bool Authenticated { get; set; }
    }

    private static readonly JsonSerializerOptions s_options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private static readonly XmlSerializer s_xml = new(typeof(BinderyConfig));

    public static BinderyConfig Load(string projectDir)
    {
        string path = System.IO.Path.Combine(projectDir, FileName);
        string legacy = System.IO.Path.Combine(projectDir, LegacyFileName);
        try
        {
            BinderyConfig config;
            if (File.Exists(path))
            {
                using var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
                config = (BinderyConfig)s_xml.Deserialize(reader, new XmlDeserializationEvents
                {
                    OnUnknownElement = (_, e) => throw new InvalidDataException($"Unknown element <{e.Element.Name}> at line {e.LineNumber}."),
                    OnUnknownAttribute = (_, e) => throw new InvalidDataException($"Unknown attribute {e.Attr.Name} at line {e.LineNumber}."),
                })!;
            }
            else if (File.Exists(legacy))
            {
                path = legacy;
                config = JsonSerializer.Deserialize<BinderyConfig>(File.ReadAllText(legacy), s_options)
                    ?? throw new InvalidDataException("Expected a JSON configuration object.");
                foreach (var framework in config.Ios.Frameworks)
                    framework.Path = System.IO.Path.Combine("native", "apple", framework.Path).Replace('\\', '/');
                foreach (var library in config.Android.Libraries)
                    library.Path = System.IO.Path.Combine("native", "android", library.Path).Replace('\\', '/');
            }
            else config = new BinderyConfig();

            config.Validate();
            return config;
        }
        catch (Exception ex) when (ex is JsonException or XmlException or InvalidOperationException or InvalidDataException or ArgumentException or NullReferenceException)
        {
            throw new InvalidDataException($"{path}: {ex.GetBaseException().Message}", ex);
        }
    }

    public void Initialize(string projectDir, OutputWriter output)
    {
        string path = System.IO.Path.Combine(projectDir, FileName);
        if (File.Exists(path)) return;
        using var buffer = new StringWriter();
        using (var xml = XmlWriter.Create(buffer, new XmlWriterSettings { OmitXmlDeclaration = true, Indent = true }))
            s_xml.Serialize(xml, this, new XmlSerializerNamespaces([XmlQualifiedName.Empty]));
        output.CreateIfMissing(path, buffer + "\n");
    }

    private void Validate()
    {
        if (Ios.Linkage is not ("dynamic" or "static") || !System.Version.TryParse(Ios.MinimumVersion, out _))
            throw new InvalidDataException("IOS requires a numeric MinimumVersion and Linkage='dynamic' or 'static'.");
        if (Android.MinSdk <= 0) throw new InvalidDataException("Android MinSdk must be positive.");
        foreach (var framework in Ios.Frameworks)
            if (!framework.Path.EndsWith(".xcframework", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("XCFramework requires a Path ending in .xcframework.");
        foreach (var package in Ios.SwiftPackages)
            if (string.IsNullOrWhiteSpace(package.Url) || !System.Version.TryParse(package.Version, out _) ||
                package.Products.Count == 0 || package.Products.Any(string.IsNullOrWhiteSpace))
                throw new InvalidDataException("SwiftPackage requires Url, Version and one or more Product elements with Name.");
        foreach (var library in Android.Libraries)
            if (System.IO.Path.GetExtension(library.Path).ToLowerInvariant() is not (".aar" or ".jar"))
                throw new InvalidDataException("Library requires a Path ending in .aar or .jar.");
        foreach (var dependency in Android.Dependencies)
        {
            if (new[] { dependency.Group, dependency.Artifact, dependency.Version }.Any(value =>
                string.IsNullOrWhiteSpace(value) || value.Any(c => char.IsWhiteSpace(c) || c is ':' or '"' or '|')))
                throw new InvalidDataException("Maven requires valid Group, Artifact and Version attributes.");
            if (dependency.Repository is { } name && name is not ("Google" or "MavenCentral" or "MavenRepo")
                && !Android.Repositories.Any(r => r.Name == name))
                throw new InvalidDataException($"Unknown Maven repository '{name}'.");
        }
        foreach (var repository in Android.Repositories)
            if (string.IsNullOrWhiteSpace(repository.Name) || !Uri.TryCreate(repository.Url, UriKind.Absolute, out _))
                throw new InvalidDataException("Repository requires Name and an absolute Url.");
        foreach (var (id, mapping) in Android.PackageMappings)
            if (id.Split(':') is not { Length: 2 } parts || parts.Any(string.IsNullOrWhiteSpace) || string.IsNullOrWhiteSpace(mapping))
                throw new InvalidDataException("PackageMapping requires Maven='group:artifact' and Use.");
    }
}
