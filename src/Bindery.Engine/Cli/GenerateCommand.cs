using System.IO.Compression;
using Bindery.Engine.Analysis;
using Bindery.Engine.Config;
using Bindery.Engine.Generators;
using Bindery.Engine.Model;
using Bindery.Engine.Native;
using Bindery.Engine.Util;

namespace Bindery.Engine.Cli;

/// <summary>Options of a generation run, filled by MSBuild (response file) or by the CLI.</summary>
public sealed class GenerateOptions
{
    public string ProjectDir { get; set; } = Directory.GetCurrentDirectory();
    public string PackageId { get; set; } = "";
    public string RootNamespace { get; set; } = "";
    public TargetPlatform Platform { get; set; } = TargetPlatform.None;
    public string? CSharpOut { get; set; }
    public List<string> Sources { get; } = [];
    public List<string> References { get; } = [];
    public List<string> Defines { get; } = [];
    public bool Nullable { get; set; } = true;
    public string? RuntimeResources { get; set; }
    public bool DryRun { get; set; }
    public bool Verbose { get; set; }

    public string AppleDir => Path.Combine(ProjectDir, "native", "apple");
    public string AndroidDir => Path.Combine(ProjectDir, "native", "android");

    /// <summary>Parses <c>--name value</c> pairs; repeated options accumulate.</summary>
    public static GenerateOptions Parse(IEnumerable<string> args)
    {
        var o = new GenerateOptions();
        // Accept both "--name value" and "--name=value" (the form MSBuild response files use).
        args = args.SelectMany(a => a.StartsWith("--", StringComparison.Ordinal) && a.IndexOf('=') is int i and > 2
            ? new[] { a[..i], a[(i + 1)..] } : [a]).ToList();
        using var e = args.GetEnumerator();
        string Next(string name) => e.MoveNext() ? e.Current : throw new ArgumentException($"{name} needs a value");
        while (e.MoveNext())
        {
            string a = e.Current;
            switch (a)
            {
                case "--project-dir": o.ProjectDir = Path.GetFullPath(Next(a)); break;
                case "--package-id": o.PackageId = Next(a); break;
                case "--root-namespace": o.RootNamespace = Next(a); break;
                case "--platform": o.Platform = Enum.Parse<TargetPlatform>(Next(a), ignoreCase: true); break;
                case "--csharp-out": o.CSharpOut = Path.GetFullPath(Next(a)); break;
                case "--source": o.Sources.Add(Path.GetFullPath(Next(a))); break;
                case "--reference": o.References.Add(Path.GetFullPath(Next(a))); break;
                case "--define": o.Defines.AddRange(Next(a).Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)); break;
                case "--nullable": o.Nullable = !string.Equals(Next(a), "disable", StringComparison.OrdinalIgnoreCase); break;
                case "--runtime-resources": o.RuntimeResources = Next(a) is { Length: > 0 } rr ? Path.GetFullPath(rr) : null; break;
                case "--dry-run": o.DryRun = true; break;
                case "--verbose": o.Verbose = true; break;
                default: throw new ArgumentException($"unknown option '{a}'");
            }
        }
        return o;
    }
}

public sealed record GenerateResult(ModuleModel? Module, DiagnosticBag Diagnostics, OutputWriter Output);

public static class GenerateCommand
{
    public static GenerateResult Run(GenerateOptions o)
    {
        var diagnostics = new DiagnosticBag();
        var output = new OutputWriter { DryRun = o.DryRun };
        BinderyConfig config;
        try { config = BinderyConfig.Load(o.ProjectDir); }
        catch (InvalidDataException ex)
        {
            diagnostics.Add(new Diagnostic(Codes.InvalidConfiguration, Severity.Error, ex.Message, Path.Combine(o.ProjectDir, BinderyConfig.FileName)));
            return new GenerateResult(null, diagnostics, output);
        }

        var input = new AnalysisInput(o.PackageId, config.Module.Prefix, config.Module.Name, o.RootNamespace,
            o.Sources.Where(s => !IsGenerated(s, o)).ToList(), o.References, o.Defines, o.Nullable);
        var module = new ContractAnalyzer(diagnostics).Analyze(input);
        if (module is null || diagnostics.HasErrors) return new GenerateResult(module, diagnostics, output);

        try
        {
            if (o.CSharpOut is not null)
            {
                var files = new CSharpGenerator(module, o.Platform).Generate();
                foreach (var (name, content) in files) output.Write(Path.Combine(o.CSharpOut, name), content);
                output.Prune(o.CSharpOut, files.Keys.Select(k => Path.Combine(o.CSharpOut, k)), "*.g.cs");
            }
            if (o.Platform == TargetPlatform.Ios) GenerateApple(o, config, module, diagnostics, output);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            diagnostics.Add(new Diagnostic(Codes.GeneratorFailure, Severity.Error, ex.Message));
        }
        return new GenerateResult(module, diagnostics, output);
    }

    /// <summary>Dynamic vendor XCFrameworks, one absolute path per line; read by Bindery.Sdk.targets.</summary>
    public const string NativeReferencesFile = "native-references.txt";

    private static bool IsGenerated(string source, GenerateOptions o) =>
        o.CSharpOut is not null && Path.GetFullPath(source).StartsWith(o.CSharpOut, StringComparison.Ordinal);

    private static void GenerateApple(GenerateOptions o, BinderyConfig config, ModuleModel module, DiagnosticBag diagnostics, OutputWriter output)
    {
        string apple = o.AppleDir;
        string generated = Path.Combine(apple, "Generated");

        var swift = new SwiftGenerator(module).Generate();
        foreach (var (name, content) in swift) output.Write(Path.Combine(generated, name), content);
        output.Prune(generated, swift.Keys.Select(k => Path.Combine(generated, k)), "*.swift");

        // User files: created once, never touched again.
        foreach (var s in module.NativeServices)
        {
            string handler = Path.Combine(apple, "Handlers", SwiftGenerator.HandlerName(s) + ".swift");
            if (output.CreateIfMissing(handler, SwiftGenerator.ScaffoldHandler(s)))
                diagnostics.Add(new Diagnostic(Codes.HandlerScaffolded, Severity.Info, $"created handler stub {Path.GetRelativePath(o.ProjectDir, handler)} for {s.InterfaceName}"));
        }
        output.CreateIfMissing(Path.Combine(apple, "User.xcconfig"), XcodeProjectGenerator.UserXcconfig());
        output.CreateIfMissing(Path.Combine(apple, "PrivacyInfo.xcprivacy"), XcodeProjectGenerator.PrivacyManifest());

        // Vendor XCFrameworks: static ones are linked into the module framework; dynamic ones must also be
        // embedded by the app, so they travel in the package's .resources sidecar as NativeReference items.
        var dynamicFrameworks = new List<string>();
        foreach (var fw in config.Ios.Frameworks)
        {
            string full = Path.GetFullPath(Path.Combine(apple, fw.Path));
            XcframeworkInfo info;
            try { info = XcframeworkInfo.Read(full); }
            catch (InvalidDataException ex)
            {
                diagnostics.Add(new Diagnostic(Codes.InvalidConfiguration, Severity.Error, $"ios.frameworks '{fw.Path}': {ex.Message}", Path.Combine(o.ProjectDir, BinderyConfig.FileName)));
                continue;
            }
            if (!info.HasIosSimulator)
                diagnostics.Add(new Diagnostic(Codes.MissingSimulatorSlice, Severity.Warning, $"{info.Name}.xcframework has no iOS simulator slice: the package will not run on the simulator."));
            if (!info.HasIosDevice)
                diagnostics.Add(new Diagnostic(Codes.MissingSimulatorSlice, Severity.Warning, $"{info.Name}.xcframework has no iOS device slice: the package will not run on a device."));
            if (info.Linkage == AppleLinkage.Dynamic) dynamicFrameworks.Add(info.Path);
        }
        if (o.CSharpOut is not null)
            output.Write(Path.Combine(o.CSharpOut, NativeReferencesFile), string.Concat(dynamicFrameworks.Order(StringComparer.Ordinal).Select(p => p + "\n")));

        var project = new XcodeProjectGenerator(module, new AppleProjectOptions(
            config.Ios.MinimumVersion,
            config.Ios.Frameworks.Select(f => f.Path).ToList(),
            config.Ios.SwiftPackages.Select(p => (p.Url, p.Version, (IReadOnlyList<string>)p.Products)).ToList(),
            HasPrivacyManifest: true));
        foreach (var (name, content) in project.Generate()) output.Write(Path.Combine(apple, name), content);

        // The core comes from the Bindery.Runtime package: expand it where the Xcode project expects it.
        if (o.RuntimeResources is null)
        {
            diagnostics.Add(new Diagnostic(Codes.RuntimeNotFound, Severity.Error,
                "BinderyCore.xcframework was not found: Bindery.Runtime must be referenced for the iOS target."));
            return;
        }
        if (!o.DryRun) ExpandCore(o.RuntimeResources, Path.Combine(apple, ".bindery"));
    }

    /// <summary>Copies BinderyCore.xcframework out of the Runtime's .resources sidecar when it changed.</summary>
    internal static void ExpandCore(string resources, string destination)
    {
        string target = Path.Combine(destination, "BinderyCore.xcframework");
        string stamp = Path.Combine(destination, "core.stamp");
        var info = File.Exists(resources) ? new FileInfo(resources) : null;
        string key = info is not null ? $"{resources}|{info.Length}|{info.LastWriteTimeUtc.Ticks}"
            : Directory.Exists(resources) ? $"{resources}|{Directory.GetLastWriteTimeUtc(Path.Combine(resources, "BinderyCore.xcframework")).Ticks}"
            : throw new InvalidDataException($"Bindery.Runtime resources not found at {resources}");
        if (Directory.Exists(target) && File.Exists(stamp) && File.ReadAllText(stamp) == key) return;

        if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
        Directory.CreateDirectory(destination);
        if (info is not null)
        {
            using var zip = ZipFile.OpenRead(resources);
            foreach (var entry in zip.Entries.Where(e => e.FullName.StartsWith("BinderyCore.xcframework/", StringComparison.Ordinal)))
            {
                string path = Path.Combine(destination, entry.FullName);
                if (entry.FullName.EndsWith('/')) { Directory.CreateDirectory(path); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                entry.ExtractToFile(path, overwrite: true);
            }
        }
        else CopyDirectory(Path.Combine(resources, "BinderyCore.xcframework"), target);
        File.WriteAllText(Path.Combine(destination, ".gitignore"), "*\n");
        File.WriteAllText(stamp, key);
    }

    private static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.EnumerateFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)), true);
        foreach (var dir in Directory.EnumerateDirectories(from)) CopyDirectory(dir, Path.Combine(to, Path.GetFileName(dir)));
    }
}
