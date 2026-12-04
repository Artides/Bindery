using System.Text.RegularExpressions;
using System.Xml.Linq;
using Bindery.Engine.Analysis;

namespace Bindery.Engine.Cli;

/// <summary>What <c>doctor</c> reads from the machine; replaced in tests.</summary>
public interface IDoctorProbe
{
    bool IsMacOS { get; }
    Tool.Result Run(string file, params string[] args);
    string? Environment(string name);
    bool DirectoryExists(string path);
    bool FileExists(string path);
    string ReadFile(string path);
    IEnumerable<string> Directories(string path, string pattern);
}

public sealed class SystemProbe : IDoctorProbe
{
    public bool IsMacOS => OperatingSystem.IsMacOS();
    public Tool.Result Run(string file, params string[] args) => Tool.Run(file, args);
    public string? Environment(string name) => System.Environment.GetEnvironmentVariable(name);
    public bool DirectoryExists(string path) => Directory.Exists(path);
    public bool FileExists(string path) => File.Exists(path);
    public string ReadFile(string path) => File.ReadAllText(path);
    public IEnumerable<string> Directories(string path, string pattern) =>
        Directory.Exists(path) ? Directory.EnumerateDirectories(path, pattern) : [];
}

/// <summary><c>bindery doctor</c>: checks the .NET SDK, the workloads, Xcode, the JDK, the Android SDK and git (BND5xxx).</summary>
public static class DoctorCommand
{
    public const int MinimumDotnetMajor = 11;
    public const int MinimumJdk = 17;

    public sealed record Check(string Name, bool Ok, string Detail, Diagnostic? Problem = null);

    public static int Run(CliOptions options, IDoctorProbe probe)
    {
        var checks = Diagnose(probe, options.Platform);
        foreach (var c in checks)
        {
            Console.WriteLine($"{(c.Ok ? "  ok " : "  !! ")} {c.Name,-12} {c.Detail}");
            if (c.Problem is not null) Console.WriteLine("       " + c.Problem);
        }
        int errors = checks.Count(c => c.Problem?.Severity == Severity.Error);
        Console.WriteLine(errors == 0 ? "\nbindery doctor: no problems found." : $"\nbindery doctor: {errors} problem(s).");
        return errors == 0 ? 0 : 1;
    }

    public static IReadOnlyList<Check> Diagnose(IDoctorProbe probe, string? platform)
    {
        bool ios = platform is null or "ios";
        bool android = platform is null or "android";
        var checks = new List<Check>();

        // .NET SDK
        var dotnet = probe.Run("dotnet", "--version");
        string? dotnetRoot = null;
        if (dotnet.ExitCode != 0)
            checks.Add(Fail(".NET SDK", "not found", Codes.WorkloadMissing, $"the .NET {MinimumDotnetMajor} SDK is required: https://dot.net"));
        else
        {
            string version = dotnet.Output.Trim();
            bool ok = int.TryParse(version.Split('.')[0], out int major) && major >= MinimumDotnetMajor;
            checks.Add(ok ? new Check(".NET SDK", true, version)
                : Fail(".NET SDK", version, Codes.WorkloadMissing, $".NET {MinimumDotnetMajor} or later is required (found {version}). Check global.json."));
            var sdks = probe.Run("dotnet", "--list-sdks");
            var line = sdks.Output.Split('\n').FirstOrDefault(l => l.StartsWith(version + " ", StringComparison.Ordinal));
            if (line is not null && Regex.Match(line, @"\[(.+)\]") is { Success: true } m) dotnetRoot = Path.GetDirectoryName(m.Groups[1].Value.TrimEnd('/', '\\'));
        }

        // Workloads
        var workloads = probe.Run("dotnet", "workload", "list");
        var installed = workloads.ExitCode == 0
            ? workloads.Output.Split('\n').Select(l => l.Trim().Split(' ')[0]).ToHashSet(StringComparer.Ordinal) : [];
        foreach (var (id, wanted) in new[] { ("ios", ios && probe.IsMacOS), ("android", android) })
        {
            if (!wanted) continue;
            checks.Add(installed.Contains(id) ? new Check($"workload", true, id)
                : Fail("workload", $"{id} missing", Codes.WorkloadMissing, $"the {id} workload is not installed: run 'dotnet workload install {id}'"));
        }

        if (ios) checks.Add(probe.IsMacOS ? Xcode(probe, dotnetRoot)
            : new Check("Xcode", false, "not on macOS", new Diagnostic(Codes.AppleHostRequired, Severity.Warning, "the iOS target can only be built on macOS: this machine can build the Android target only")));
        if (android)
        {
            checks.Add(Jdk(probe));
            checks.Add(AndroidSdk(probe));
        }

        var git = probe.Run("git", "--version");
        checks.Add(git.ExitCode == 0 ? new Check("git", true, git.Output.Trim().Replace("git version ", ""))
            : Fail("git", "not found", Codes.GitUnavailable, "git is required by 'bindery sync', which compares the contracts with a git revision", Severity.Warning));
        return checks;
    }

    private static Check Xcode(IDoctorProbe probe, string? dotnetRoot)
    {
        var result = probe.Run("xcodebuild", "-version");
        var match = Regex.Match(result.Output, @"Xcode (\d+(\.\d+)*)");
        if (result.ExitCode != 0 || !match.Success)
            return Fail("Xcode", "not found", Codes.XcodeMissing,
                "Xcode is required for the iOS target: install it from the App Store, then run 'sudo xcode-select -s /Applications/Xcode.app'");
        string version = match.Groups[1].Value;
        string developerDir = probe.Environment("DEVELOPER_DIR") ?? probe.Run("xcode-select", "-p").Output.Trim();

        string? required = RequiredXcode(probe, dotnetRoot);
        if (required is null || SameMajorMinor(version, required))
            return new Check("Xcode", true, $"{version} ({developerDir})");

        string hint = probe.Directories("/Applications", "Xcode*.app")
            .Select(app => (app, v: XcodeVersionOf(probe, app)))
            .Where(x => x.v is not null && SameMajorMinor(x.v, required))
            .Select(x => $": export DEVELOPER_DIR={x.app}/Contents/Developer")
            .FirstOrDefault() ?? $": install Xcode {required} and select it with xcode-select or DEVELOPER_DIR";
        return Fail("Xcode", $"{version} ({developerDir})", Codes.XcodeVersion,
            $"the installed iOS workload requires Xcode {required}, the selected one is {version}{hint}");
    }

    /// <summary>The iOS SDK pack of the newest .NET workload states the Xcode it was built for.</summary>
    internal static string? RequiredXcode(IDoctorProbe probe, string? dotnetRoot)
    {
        if (dotnetRoot is null) return null;
        var pack = probe.Directories(Path.Combine(dotnetRoot, "packs"), $"Microsoft.iOS.Sdk.net{MinimumDotnetMajor}.0_*")
            .SelectMany(p => probe.Directories(p, "*")).Order(StringComparer.Ordinal).LastOrDefault();
        string? plist = pack is null ? null : Path.Combine(pack, "Versions.plist");
        if (plist is null || !probe.FileExists(plist)) return null;
        return PlistString(probe.ReadFile(plist), "RecommendedXcodeVersion");
    }

    private static string? XcodeVersionOf(IDoctorProbe probe, string app)
    {
        string plist = Path.Combine(app, "Contents", "version.plist");
        return probe.FileExists(plist) ? PlistString(probe.ReadFile(plist), "CFBundleShortVersionString") : null;
    }

    internal static string? PlistString(string xml, string key)
    {
        try
        {
            var dict = XDocument.Parse(xml).Root?.Element("dict");
            var keyElement = dict?.Elements("key").FirstOrDefault(k => k.Value == key);
            return (keyElement?.NextNode as XElement)?.Value;
        }
        catch (System.Xml.XmlException) { return null; }
    }

    private static bool SameMajorMinor(string a, string b) =>
        string.Join('.', a.Split('.').Take(2).Select(int.Parse)) == string.Join('.', b.Split('.').Take(2).Select(int.Parse))
        || (a.Split('.').Length == 1 && a == b.Split('.')[0]);

    private static Check Jdk(IDoctorProbe probe)
    {
        string java = probe.Environment("JAVA_HOME") is { Length: > 0 } home ? Path.Combine(home, "bin", "java") : "java";
        var result = probe.Run(java, "-version");
        // java -version writes to stderr: 'openjdk version "21.0.10"' or 'java version "1.8.0_402"'.
        var match = Regex.Match(result.Error + result.Output, "version \"(\\d+)(\\.(\\d+))?");
        if (result.ExitCode != 0 || !match.Success)
            return Fail("JDK", "not found", Codes.JdkMissing, $"a JDK {MinimumJdk}+ is required for the Android target: install Microsoft OpenJDK or set JAVA_HOME");
        int major = int.Parse(match.Groups[1].Value);
        if (major == 1 && match.Groups[3].Success) major = int.Parse(match.Groups[3].Value);
        return major >= MinimumJdk ? new Check("JDK", true, major.ToString())
            : Fail("JDK", major.ToString(), Codes.JdkMissing, $"JDK {major} is too old: the Android target needs JDK {MinimumJdk}+ (set JAVA_HOME)");
    }

    private static Check AndroidSdk(IDoctorProbe probe)
    {
        string? home = probe.Environment("HOME");
        var candidates = new[]
        {
            probe.Environment("ANDROID_HOME"), probe.Environment("ANDROID_SDK_ROOT"),
            home is null ? null : Path.Combine(home, "Library", "Android", "sdk"),
            home is null ? null : Path.Combine(home, "Android", "Sdk"),
            probe.Environment("LOCALAPPDATA") is { } local ? Path.Combine(local, "Android", "Sdk") : null,
        };
        string? sdk = candidates.FirstOrDefault(c => !string.IsNullOrEmpty(c)
            && (probe.DirectoryExists(Path.Combine(c, "platform-tools")) || probe.DirectoryExists(Path.Combine(c, "build-tools"))));
        return sdk is not null ? new Check("Android SDK", true, sdk)
            : Fail("Android SDK", "not found", Codes.AndroidSdkMissing, "the Android SDK was not found: set ANDROID_HOME, or run 'dotnet build -t:InstallAndroidDependencies' on an Android project");
    }

    private static Check Fail(string name, string detail, string code, string message, Severity severity = Severity.Error) =>
        new(name, false, detail, new Diagnostic(code, severity, message));
}
