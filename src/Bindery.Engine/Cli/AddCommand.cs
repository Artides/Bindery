using Bindery.Engine.Analysis;
using Bindery.Engine.Config;
using Bindery.Engine.Native;

namespace Bindery.Engine.Cli;

/// <summary>
/// <c>bindery add ios --xcframework &lt;path&gt;</c> copies a vendor XCFramework into
/// <c>native/apple/Frameworks</c>; <c>bindery add ios --spm &lt;url&gt; --version &lt;v&gt; --product &lt;p&gt;</c>
/// declares a Swift package. Both update <c>bindery.json</c>; the next build regenerates the Xcode project.
/// <c>bindery add android --maven g:a:v | --aar &lt;path&gt; | --jar &lt;path&gt;</c> declares an Android dependency,
/// resolves the Maven closure with Gradle and writes <c>native/android/Bindery.Dependencies.props</c> (§6.4).
/// </summary>
public static class AddCommand
{
    public static int Run(CliOptions options)
    {
        string? platform = options.Positionals.FirstOrDefault() ?? options.Platform;
        if (platform is not ("ios" or "android"))
            return Commands.Fail("usage: bindery add ios --xcframework <path> [--no-redistribute] | --spm <url> --version <v> --product <name>\n" +
                                 "       bindery add android --maven <group:artifact:version> [--repository <name>] | --aar <path> | --jar <path> [--no-redistribute]");

        string dir = Path.GetDirectoryName(options.ResolveProject())!;
        BinderyConfig config;
        try { config = BinderyConfig.Load(dir); }
        catch (InvalidDataException ex) { return Commands.Fail(ex.Message, Codes.InvalidConfiguration); }
        if (platform == "android") return AddAndroid(options, dir, config);

        int exit = 0;
        foreach (var path in options.All("--xcframework")) exit |= AddXcframework(options, dir, config, path);
        if (options.Value("--spm") is { } url) exit |= AddSwiftPackage(options, config, url);
        if (options.All("--xcframework").Count == 0 && options.Value("--spm") is null)
            return Commands.Fail("nothing to add: use --xcframework or --spm");
        if (exit != 0) return exit;

        if (options.DryRun) Console.WriteLine($"bindery: would update {BinderyConfig.FileName}:\n{config.ToJson()}");
        else
        {
            config.Save(dir);
            Console.WriteLine($"bindery: updated {BinderyConfig.FileName}. Build the project to regenerate the Xcode project.");
        }
        return 0;
    }

    private static int AddXcframework(CliOptions o, string dir, BinderyConfig config, string source)
    {
        XcframeworkInfo info;
        try { info = XcframeworkInfo.Read(source); }
        catch (InvalidDataException ex) { return Commands.Fail(ex.Message, Codes.InvalidConfiguration); }

        string apple = Path.Combine(dir, "native", "apple");
        string destination = Path.Combine(apple, "Frameworks", info.Name + ".xcframework");
        string relative = Path.GetRelativePath(apple, destination).Replace('\\', '/');

        if (!info.HasIosSimulator)
            Console.WriteLine(new Diagnostic(Codes.MissingSimulatorSlice, Severity.Warning, $"{info.Name}.xcframework has no iOS simulator slice: the package will not run on the simulator."));
        if (!info.HasIosDevice)
            Console.WriteLine(new Diagnostic(Codes.MissingSimulatorSlice, Severity.Warning, $"{info.Name}.xcframework has no iOS device slice: the package will not run on a device."));
        if (!info.HasPrivacyManifest)
            Console.WriteLine(new Diagnostic(Codes.MissingPrivacyManifest, Severity.Warning,
                $"{info.Name}.xcframework has no PrivacyInfo.xcprivacy: if the SDK uses required-reason APIs or collects data, App Store Connect will reject the app. Ask the vendor for a manifest, or declare its usage in native/apple/PrivacyInfo.xcprivacy."));

        if (Path.GetFullPath(source).TrimEnd('/') != destination)
        {
            Console.WriteLine($"bindery: {(o.DryRun ? "would copy" : "copying")} {info.Name}.xcframework ({info.Linkage.ToString().ToLowerInvariant()}) to native/apple/{relative}");
            if (!o.DryRun)
            {
                if (Directory.Exists(destination)) Directory.Delete(destination, recursive: true);
                CopyDirectory(info.Path, destination);
            }
        }
        config.Ios.Frameworks.RemoveAll(f => f.Path == relative);
        config.Ios.Frameworks.Add(new BinderyConfig.AppleFramework { Path = relative, Redistribute = !o.Flags.Contains("--no-redistribute") });
        return 0;
    }

    private static int AddSwiftPackage(CliOptions o, BinderyConfig config, string url)
    {
        string? version = o.Value("--version");
        var products = o.All("--product");
        if (version is null || products.Count == 0)
            return Commands.Fail("--spm needs --version <minimum version> and at least one --product");
        var existing = config.Ios.SwiftPackages.FirstOrDefault(p => string.Equals(p.Url, url, StringComparison.OrdinalIgnoreCase));
        if (existing is null) config.Ios.SwiftPackages.Add(existing = new BinderyConfig.SwiftPackage { Url = url });
        existing.Version = version;
        existing.Products = existing.Products.Union(products).ToList();
        Console.WriteLine($"bindery: Swift package {url} from {version}, products {string.Join(", ", existing.Products)}");
        return 0;
    }

    private static int AddAndroid(CliOptions o, string dir, BinderyConfig config)
    {
        string android = Path.Combine(dir, "native", "android");
        bool redistribute = !o.Flags.Contains("--no-redistribute");
        foreach (var coordinate in o.All("--maven"))
        {
            if (coordinate.Split(':') is not { Length: 3 } parts || parts.Any(p => p.Length == 0))
                return Commands.Fail($"'{coordinate}' is not a Maven coordinate: use group:artifact:version");
            config.Android.Dependencies.RemoveAll(d => d.Coordinate.StartsWith($"{parts[0]}:{parts[1]}:", StringComparison.Ordinal));
            config.Android.Dependencies.Add(new BinderyConfig.MavenDependency { Coordinate = coordinate, Repository = o.Value("--repository"), Redistribute = redistribute });
        }
        foreach (var source in o.All("--aar").Concat(o.All("--jar")))
        {
            if (!File.Exists(source)) return Commands.Fail($"file not found: {source}");
            string relative = "libs/" + Path.GetFileName(source);
            string destination = Path.Combine(android, relative);
            if (Path.GetFullPath(source) != destination)
            {
                Console.WriteLine($"bindery: {(o.DryRun ? "would copy" : "copying")} {Path.GetFileName(source)} to native/android/{relative}");
                if (!o.DryRun)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    File.Copy(source, destination, overwrite: true);
                }
            }
            config.Android.Libraries.RemoveAll(l => l.Path == relative);
            config.Android.Libraries.Add(new BinderyConfig.LocalLibrary { Path = relative, Redistribute = redistribute });
        }

        // Every run resolves the whole closure again: the props file always matches bindery.json.
        IReadOnlyList<AndroidDependencyDecision> decisions;
        string work = Path.Combine(Path.GetTempPath(), "bindery-resolve-" + Guid.NewGuid().ToString("N"));
        try
        {
            var components = AndroidDependencies.Resolve(config, work, Console.WriteLine);
            decisions = components.Count == 0 ? [] : AndroidDependencies.Decide(components, config,
                AndroidDependencies.MicrosoftPackages(Console.WriteLine), AndroidDependencies.NuGetOrgVersions(o.Verbose ? Console.WriteLine : null));
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or System.Net.Http.HttpRequestException)
        {
            return Commands.Fail(ex.Message, Codes.DependencyResolution);
        }
        finally
        {
            if (Directory.Exists(work)) Directory.Delete(work, recursive: true);
        }

        foreach (var d in decisions.Where(d => d is not AndroidDependencyDecision.Transitive || o.Verbose))
            Console.WriteLine(d switch
            {
                AndroidDependencyDecision.NuGet n => $"  {n.Component,-60} → NuGet {n.PackageId} {n.PackageVersion}",
                AndroidDependencyDecision.Maven m => $"  {m.Component,-60} → embedded (AndroidMavenLibrary{(m.Component.Repository == "Google" ? ", Google" : "")})",
                AndroidDependencyDecision.Transitive => $"  {d.Component,-60} → comes with the NuGet packages above",
                _ => $"  {d.Component,-60} → ignored (packageMappings)",
            });
        if (decisions.Count(d => d is AndroidDependencyDecision.Transitive) is > 0 and var transitive && !o.Verbose)
            Console.WriteLine($"  {transitive} more components come with those NuGet packages (--verbose lists them)");
        foreach (var lib in config.Android.Libraries)
            Console.WriteLine($"  {"native/android/" + lib.Path,-60} → embedded (AndroidLibrary)");

        string props = AndroidDependencies.Props(config, decisions);
        if (o.DryRun)
        {
            Console.WriteLine($"bindery: would update {BinderyConfig.FileName}:\n{config.ToJson()}");
            Console.WriteLine($"bindery: would write native/android/{AndroidDependencies.PropsFile}:\n{props}");
            return 0;
        }
        config.Save(dir);
        Directory.CreateDirectory(android);
        File.WriteAllText(Path.Combine(android, AndroidDependencies.PropsFile), props);
        Console.WriteLine($"bindery: updated {BinderyConfig.FileName} and native/android/{AndroidDependencies.PropsFile}.");
        Console.WriteLine($"""
            If the integration project does not already import the generated props, add:
              <Import Project="native/android/{AndroidDependencies.PropsFile}" />
            Build the project to regenerate the Gradle project.
            """);
        return 0;
    }

    /// <summary>Keeps symbolic links (framework bundles use them for Versions/Current).</summary>
    private static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var entry in new DirectoryInfo(from).EnumerateFileSystemInfos())
        {
            string target = Path.Combine(to, entry.Name);
            if (entry.LinkTarget is { } link) File.CreateSymbolicLink(target, link);
            else if (entry is DirectoryInfo d) CopyDirectory(d.FullName, target);
            else File.Copy(entry.FullName, target, overwrite: true);
        }
    }
}
