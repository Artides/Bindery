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
    /// <summary>The bindery-core AAR of the referenced Bindery (Android target).</summary>
    public string? AndroidCore { get; set; }
    public bool DryRun { get; set; }
    public bool Verbose { get; set; }

    public string? AssetsFile { get; set; }
    public string? Framework { get; set; }
    public string? AndroidSdk { get; set; }
    public string? JavaSdk { get; set; }

    public string AppleDir => Path.Combine(ProjectDir, "native", "apple");
    public string AndroidDir => Path.Combine(ProjectDir, "native", "android");

    /// <summary>Parses <c>--name value</c> pairs; repeated options accumulate.</summary>
    public static GenerateOptions Parse(IEnumerable<string> args)
    {
        var options = new GenerateOptions();
        // Accept both "--name value" and "--name=value" (the form MSBuild response files use).
        args = args.SelectMany(argument => argument.StartsWith("--", StringComparison.Ordinal) && argument.IndexOf('=') is int separatorIndex and > 2
            ? new[] { argument[..separatorIndex], argument[(separatorIndex + 1)..] } : [argument]).ToList();
        using var arguments = args.GetEnumerator();
        string ReadOptionValue(string name) => arguments.MoveNext() ? arguments.Current : throw new ArgumentException($"{name} needs a value");
        while (arguments.MoveNext())
        {
            string argument = arguments.Current;
            switch (argument)
            {
                case "--project-dir": options.ProjectDir = Path.GetFullPath(ReadOptionValue(argument)); break;
                case "--package-id": options.PackageId = ReadOptionValue(argument); break;
                case "--root-namespace": options.RootNamespace = ReadOptionValue(argument); break;
                case "--platform": options.Platform = Enum.Parse<TargetPlatform>(ReadOptionValue(argument), ignoreCase: true); break;
                case "--csharp-out": options.CSharpOut = Path.GetFullPath(ReadOptionValue(argument)); break;
                case "--source": options.Sources.Add(Path.GetFullPath(ReadOptionValue(argument))); break;
                case "--reference": options.References.Add(Path.GetFullPath(ReadOptionValue(argument))); break;
                case "--define": options.Defines.AddRange(ReadOptionValue(argument).Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)); break;
                case "--nullable": options.Nullable = !string.Equals(ReadOptionValue(argument), "disable", StringComparison.OrdinalIgnoreCase); break;
                case "--runtime-resources": options.RuntimeResources = ReadOptionValue(argument) is { Length: > 0 } resourcesPath ? Path.GetFullPath(resourcesPath) : null; break;
                case "--android-core": options.AndroidCore = ReadOptionValue(argument) is { Length: > 0 } androidCorePath ? Path.GetFullPath(androidCorePath) : null; break;
                case "--assets": options.AssetsFile = ReadOptionValue(argument); break;
                case "--framework": options.Framework = ReadOptionValue(argument); break;
                case "--android-sdk": options.AndroidSdk = ReadOptionValue(argument); break;
                case "--java-sdk": options.JavaSdk = ReadOptionValue(argument); break;
                case "--dry-run": options.DryRun = true; break;
                case "--verbose": options.Verbose = true; break;
                default: throw new ArgumentException($"unknown option '{argument}'");
            }
        }
        return options;
    }
}

public sealed record GenerateResult(ModuleModel? Module, DiagnosticBag Diagnostics, OutputWriter Output);

public static class GenerateCommand
{
    public static GenerateResult GenerateBindings(GenerateOptions options)
    {
        var diagnostics = new DiagnosticBag();
        var output = new OutputWriter { DryRun = options.DryRun };
        BinderyConfig config;
        try
        {
            config = BinderyConfig.Load(options.ProjectDir);
            config.Initialize(options.ProjectDir, output);
            output.CreateIfMissing(Path.Combine(options.ProjectDir, "native", ".gitignore"), NativeGitignore);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            diagnostics.Add(new Diagnostic(Codes.InvalidConfiguration, Severity.Error, ex.Message, Path.Combine(options.ProjectDir, BinderyConfig.FileName)));
            return new GenerateResult(null, diagnostics, output);
        }

        var input = new AnalysisInput(options.PackageId, config.Module.Prefix, config.Module.Name, options.RootNamespace,
            options.Sources.Where(s => !IsGeneratedCSharpSource(s, options)).ToList(), options.References, options.Defines, options.Nullable);
        var module = new ContractAnalyzer(diagnostics).Analyze(input);
        if (module is null || diagnostics.HasErrors) return new GenerateResult(module, diagnostics, output);

        try
        {
            if (options.CSharpOut is not null)
            {
                var files = new CSharpGenerator(module, options.Platform).Generate();
                foreach (var (name, content) in files) output.Write(Path.Combine(options.CSharpOut, name), content);
                output.DeleteStaleGeneratedFiles(options.CSharpOut, files.Keys.Select(k => Path.Combine(options.CSharpOut, k)), "*.g.cs");
            }
            if (options.Platform == TargetPlatform.Ios) GenerateApple(options, config, module, diagnostics, output);
            if (options.Platform == TargetPlatform.Android) GenerateAndroid(options, config, module, diagnostics, output);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            diagnostics.Add(new Diagnostic(Codes.GeneratorFailure, Severity.Error, ex.Message));
        }
        return new GenerateResult(module, diagnostics, output);
    }

    private const string NativeGitignore = """
        # Bindery: rewritten at every build, or extracted from packages
        apple/Generated/
        apple/.bindery/
        android/**/generated/
        android/.bindery/
        # Native build outputs and per-user IDE state
        **/build/
        **/.gradle/
        **/xcuserdata/
        *.xcuserstate

        """;

    /// <summary>Dynamic vendor XCFrameworks, one absolute path per line; read by Bindery.Integration.targets.</summary>
    public const string NativeReferencesFile = "native-references.txt";

    private static bool IsGeneratedCSharpSource(string source, GenerateOptions options) =>
        options.CSharpOut is not null && Path.GetFullPath(source).StartsWith(options.CSharpOut, StringComparison.Ordinal);

    private static void GenerateApple(GenerateOptions options, BinderyConfig config, ModuleModel module, DiagnosticBag diagnostics, OutputWriter output)
    {
        if (config.Ios.Linkage != "dynamic")
            throw new InvalidDataException("Bindery's generated iOS bridge requires IOS Linkage='dynamic'. Static vendor XCFrameworks can be linked into it.");
        string appleDirectory = options.AppleDir;
        string generatedDirectory = Path.Combine(appleDirectory, "Generated");

        var swiftFiles = new SwiftGenerator(module).Generate();
        foreach (var (name, content) in swiftFiles) output.Write(Path.Combine(generatedDirectory, name), content);
        output.DeleteStaleGeneratedFiles(generatedDirectory, swiftFiles.Keys.Select(k => Path.Combine(generatedDirectory, k)), "*.swift");

        foreach (var service in module.NativeServices)
        {
            string handlerPath = Path.Combine(appleDirectory, "Handlers", SwiftGenerator.HandlerName(service) + ".swift");
            if (output.CreateIfMissing(handlerPath, SwiftGenerator.ScaffoldHandler(service)))
                diagnostics.Add(new Diagnostic(Codes.HandlerScaffolded, Severity.Info, $"created handler stub {Path.GetRelativePath(options.ProjectDir, handlerPath)} for {service.InterfaceName}"));
        }
        output.CreateIfMissing(Path.Combine(appleDirectory, "User.xcconfig"), XcodeProjectGenerator.UserXcconfig());
        output.CreateIfMissing(Path.Combine(appleDirectory, "PrivacyInfo.xcprivacy"), XcodeProjectGenerator.PrivacyManifest());

        // Vendor XCFrameworks: static ones are linked into the module framework; dynamic ones must also be
        // embedded by the app, so they travel in the package's .resources sidecar as NativeReference items.
        var dynamicFrameworks = new List<string>();
        foreach (var framework in config.Ios.Frameworks)
        {
            string frameworkPath = Path.GetFullPath(framework.Path, options.ProjectDir);
            XcframeworkInfo info;
            try { info = XcframeworkInfo.Read(frameworkPath); }
            catch (InvalidDataException ex)
            {
                diagnostics.Add(new Diagnostic(Codes.InvalidConfiguration, Severity.Error, $"ios.frameworks '{framework.Path}': {ex.Message}", Path.Combine(options.ProjectDir, BinderyConfig.FileName)));
                continue;
            }
            if (!info.HasIosSimulator)
                diagnostics.Add(new Diagnostic(Codes.MissingSimulatorSlice, Severity.Warning, $"{info.Name}.xcframework has no iOS simulator slice: the package will not run on the simulator."));
            if (!info.HasIosDevice)
                diagnostics.Add(new Diagnostic(Codes.MissingSimulatorSlice, Severity.Warning, $"{info.Name}.xcframework has no iOS device slice: the package will not run on a device."));
            if (!info.HasPrivacyManifest)
                diagnostics.Add(new Diagnostic(Codes.MissingPrivacyManifest, Severity.Warning,
                    $"{info.Name}.xcframework has no PrivacyInfo.xcprivacy. Check the SDK's privacy requirements."));
            if (info.Linkage == AppleLinkage.Dynamic && framework.Redistribute) dynamicFrameworks.Add(info.Path);
        }
        if (options.CSharpOut is not null)
            output.Write(Path.Combine(options.CSharpOut, NativeReferencesFile), string.Concat(dynamicFrameworks.Order(StringComparer.Ordinal).Select(p => p + "\n")));

        var project = new XcodeProjectGenerator(module, new AppleProjectOptions(
            config.Ios.MinimumVersion,
            config.Ios.Frameworks.Select(f => Path.GetRelativePath(appleDirectory, Path.GetFullPath(f.Path, options.ProjectDir)).Replace('\\', '/')).ToList(),
            config.Ios.SwiftPackages.Select(p => (p.Url, p.Version, (IReadOnlyList<string>)p.Products)).ToList(),
            HasPrivacyManifest: true));
        foreach (var (name, content) in project.Generate()) output.Write(Path.Combine(appleDirectory, name), content);
        if (options.CSharpOut is not null)
            output.Write(Path.Combine(options.CSharpOut, "xcode-project.txt"), Path.Combine(appleDirectory, module.ModuleName + ".xcodeproj"));

        // The core travels with Bindery.dll: expand it where the Xcode project expects it.
        if (options.RuntimeResources is null)
        {
            diagnostics.Add(new Diagnostic(Codes.RuntimeNotFound, Severity.Error,
                "BinderyCore.xcframework was not found: the iOS target needs the native assets from the Bindery package."));
            return;
        }
        if (!options.DryRun) CopyAppleCoreFrameworkIfChanged(options.RuntimeResources, Path.Combine(appleDirectory, ".bindery"));
    }

    private static void GenerateAndroid(GenerateOptions options, BinderyConfig config, ModuleModel module, DiagnosticBag diagnostics, OutputWriter output)
    {
        string androidDirectory = options.AndroidDir;
        string bridgeDirectory = Path.Combine(androidDirectory, GradleProjectGenerator.ModuleDirectory);
        string mainDirectory = Path.Combine(bridgeDirectory, "src", "main");
        string generatedDirectory = Path.Combine(mainDirectory, "kotlin", "generated");

        var kotlinFiles = new KotlinGenerator(module).Generate();
        foreach (var (name, content) in kotlinFiles) output.Write(Path.Combine(generatedDirectory, name), content);
        output.DeleteStaleGeneratedFiles(generatedDirectory, kotlinFiles.Keys.Select(k => Path.Combine(generatedDirectory, k)), "*.kt");

        foreach (var service in module.NativeServices)
        {
            string handlerPath = Path.Combine(mainDirectory, "kotlin", "handlers", KotlinGenerator.HandlerName(service) + ".kt");
            if (output.CreateIfMissing(handlerPath, KotlinGenerator.ScaffoldHandler(module, service)))
                diagnostics.Add(new Diagnostic(Codes.HandlerScaffolded, Severity.Info, $"created handler stub {Path.GetRelativePath(options.ProjectDir, handlerPath)} for {service.InterfaceName}"));
        }
        output.CreateIfMissing(Path.Combine(mainDirectory, "AndroidManifest.xml"), GradleProjectGenerator.Manifest());
        output.CreateIfMissing(Path.Combine(mainDirectory, "consumer-rules.pro"), GradleProjectGenerator.ConsumerRules());

        // Handlers compile against the SDKs; the app gets them from NuGet or from this package (§6.4).
        var compileOnly = config.Android.Dependencies.Select(d => d.Coordinate)
            .Concat(config.Android.Libraries.Select(l =>
            {
                string relative = Path.GetRelativePath(bridgeDirectory, Path.GetFullPath(l.Path, options.ProjectDir)).Replace('\\', '/');
                return $"files({GradleProjectGenerator.Quote(relative)})";
            })).ToList();
        var project = new GradleProjectGenerator(module, new AndroidProjectOptions(config.Android.MinSdk, compileOnly,
            config.Android.Repositories.Select(r => (r.Name, r.Url, r.Authenticated)).ToList(),
            config.Android.Dependencies.Where(d => d.Repository is not null).Select(d => (d.Group, d.Artifact, d.Repository!)).ToList()));
        foreach (var (name, content) in project.Generate()) output.Write(Path.Combine(androidDirectory, name), content);
        output.WriteBytes(Path.Combine(androidDirectory, "gradle", "wrapper", "gradle-wrapper.jar"), ReadEmbeddedResource("gradle/gradle-wrapper.jar"));
        output.WriteBytes(Path.Combine(androidDirectory, "gradlew.bat"), ReadEmbeddedResource("gradle/gradlew.bat"));
        string gradlew = Path.Combine(androidDirectory, "gradlew");
        output.WriteBytes(gradlew, ReadEmbeddedResource("gradle/gradlew"));
        if (!options.DryRun && !OperatingSystem.IsWindows())
            File.SetUnixFileMode(gradlew, File.GetUnixFileMode(gradlew) | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);

        // The core classes come from the Bindery AAR: the module compiles against them (compileOnly).
        if (options.AndroidCore is null)
        {
            diagnostics.Add(new Diagnostic(Codes.RuntimeNotFound, Severity.Error,
                "bindery-core.aar was not found: the Android target needs the native assets from the Bindery package."));
            return;
        }
        if (!options.DryRun) ExtractAndroidCoreClassesIfChanged(options.AndroidCore, Path.Combine(androidDirectory, ".bindery"));
    }

    internal static byte[] ReadEmbeddedResource(string name)
    {
        using var stream = typeof(GenerateCommand).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidDataException($"missing embedded resource {name}");
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    internal static void ExtractAndroidCoreClassesIfChanged(string aar, string destination)
    {
        string target = Path.Combine(destination, Path.GetFileName(GradleProjectGenerator.CoreJar));
        string stamp = Path.Combine(destination, "core.stamp");
        var info = new FileInfo(aar);
        if (!info.Exists) throw new InvalidDataException($"bindery-core AAR not found at {aar}");
        string key = $"{aar}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
        if (File.Exists(target) && File.Exists(stamp) && File.ReadAllText(stamp) == key) return;

        Directory.CreateDirectory(destination);
        using (var zip = ZipFile.OpenRead(aar))
        {
            var classes = zip.GetEntry("classes.jar") ?? throw new InvalidDataException($"{aar} has no classes.jar");
            classes.ExtractToFile(target, overwrite: true);
        }
        File.WriteAllText(Path.Combine(destination, ".gitignore"), "*\n");
        File.WriteAllText(stamp, key);
    }

    internal static void CopyAppleCoreFrameworkIfChanged(string resources, string destination)
    {
        string target = Path.Combine(destination, "BinderyCore.xcframework");
        string stamp = Path.Combine(destination, "core.stamp");
        var info = File.Exists(resources) ? new FileInfo(resources) : null;
        string key = info is not null ? $"{resources}|{info.Length}|{info.LastWriteTimeUtc.Ticks}"
            : Directory.Exists(resources) ? $"{resources}|{Directory.GetLastWriteTimeUtc(Path.Combine(resources, "BinderyCore.xcframework")).Ticks}"
            : throw new InvalidDataException($"Bindery resources not found at {resources}");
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
