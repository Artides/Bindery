using Bindery.Engine.Analysis;
using Bindery.Engine.Config;
using Bindery.Engine.Native;

namespace Bindery.Engine.Cli;

/// <summary>
/// <c>bindery add ios --xcframework &lt;path&gt;</c> copies a vendor XCFramework into
/// <c>native/apple/Frameworks</c>; <c>bindery add ios --spm &lt;url&gt; --version &lt;v&gt; --product &lt;p&gt;</c>
/// declares a Swift package. Both update <c>bindery.json</c>; the next build regenerates the Xcode project.
/// </summary>
public static class AddCommand
{
    public static int Run(CliOptions o)
    {
        string? platform = o.Positionals.FirstOrDefault() ?? o.Platform;
        if (platform == "android")
            return Commands.Fail("'bindery add android' is not available yet: Android dependencies arrive with M4.");
        if (platform != "ios")
            return Commands.Fail("usage: bindery add ios --xcframework <path> [--no-redistribute] | --spm <url> --version <v> --product <name>");

        string dir = Path.GetDirectoryName(o.ResolveProject())!;
        BinderyConfig config;
        try { config = BinderyConfig.Load(dir); }
        catch (InvalidDataException ex) { return Commands.Fail(ex.Message, Codes.InvalidConfiguration); }

        int exit = 0;
        foreach (var path in o.All("--xcframework")) exit |= AddXcframework(o, dir, config, path);
        if (o.Value("--spm") is { } url) exit |= AddSwiftPackage(o, config, url);
        if (o.All("--xcframework").Count == 0 && o.Value("--spm") is null)
            return Commands.Fail("nothing to add: use --xcframework or --spm");
        if (exit != 0) return exit;

        if (o.DryRun) Console.WriteLine($"bindery: would update {BinderyConfig.FileName}:\n{config.ToJson()}");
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
