using System.Diagnostics;

namespace Bindery.Engine.Cli;

/// <summary>Options shared by the user-facing commands (§M3) plus command-specific ones.</summary>
public sealed class CliOptions
{
    private static readonly HashSet<string> s_flags = ["--dry-run", "--verbose", "--force", "--fail-on-breaking", "--no-redistribute"];

    public string? Project { get; private set; }
    public string? Framework { get; private set; }
    public string Configuration { get; private set; } = "Debug";
    public string? Platform { get; private set; }
    public string? Output { get; private set; }
    public bool DryRun { get; private set; }
    public bool Verbose { get; private set; }
    public List<string> Positionals { get; } = [];
    public Dictionary<string, List<string>> Values { get; } = new(StringComparer.Ordinal);
    public HashSet<string> Flags { get; } = new(StringComparer.Ordinal);

    public string? Value(string name) => Values.TryGetValue(name, out var v) ? v[^1] : null;
    public IReadOnlyList<string> All(string name) => Values.TryGetValue(name, out var v) ? v : [];

    /// <param name="known">Command-specific options that take a value, e.g. <c>--xcframework</c>.</param>
    public static CliOptions Parse(IEnumerable<string> args, params string[] known)
    {
        var o = new CliOptions();
        var list = args.SelectMany(a => a.StartsWith("--", StringComparison.Ordinal) && a.IndexOf('=') is int i and > 2
            ? new[] { a[..i], a[(i + 1)..] } : [a]).ToList();
        for (int i = 0; i < list.Count; i++)
        {
            string a = list[i];
            string Next() => i + 1 < list.Count ? list[++i] : throw new ArgumentException($"{a} needs a value");
            switch (a)
            {
                case "--project" or "-p": o.Project = Next(); break;
                case "--framework" or "-f": o.Framework = Next(); break;
                case "--configuration" or "-c": o.Configuration = Next(); break;
                case "--platform": o.Platform = Next().ToLowerInvariant(); break;
                case "--output" or "-o": o.Output = Next(); break;
                case "--dry-run": o.DryRun = true; break;
                case "--verbose" or "-v": o.Verbose = true; break;
                default:
                    if (s_flags.Contains(a)) o.Flags.Add(a);
                    else if (known.Contains(a)) { if (!o.Values.TryGetValue(a, out var v)) o.Values[a] = v = []; v.Add(Next()); }
                    else if (a.StartsWith('-')) throw new ArgumentException($"unknown option '{a}'");
                    else o.Positionals.Add(a);
                    break;
            }
        }
        if (o.Platform is not (null or "ios" or "android")) throw new ArgumentException($"--platform must be ios or android, not '{o.Platform}'");
        return o;
    }

    /// <summary>The integration project: <c>--project</c> (file or directory) or the single .csproj in the current directory.</summary>
    public string ResolveProject()
    {
        string path = Path.GetFullPath(Project ?? Directory.GetCurrentDirectory());
        if (File.Exists(path)) return path;
        if (!Directory.Exists(path)) throw new ArgumentException($"project not found: {path}");
        var projects = Directory.GetFiles(path, "*.csproj");
        return projects.Length switch
        {
            1 => projects[0],
            0 => throw new ArgumentException($"no .csproj in {path}: use --project"),
            _ => throw new ArgumentException($"several projects in {path}: use --project"),
        };
    }
}

/// <summary>Runs an external tool and captures its output.</summary>
public static class Tool
{
    public sealed record Result(int ExitCode, string Output, string Error);

    public static Result Run(string file, IEnumerable<string> args, string? workingDirectory = null, IDictionary<string, string?>? environment = null)
    {
        var psi = new ProcessStartInfo(file)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = workingDirectory ?? Directory.GetCurrentDirectory(),
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        if (environment is not null)
            foreach (var (k, v) in environment) psi.Environment[k] = v;
        try
        {
            using var p = Process.Start(psi)!;
            var stdout = p.StandardOutput.ReadToEndAsync();
            var stderr = p.StandardError.ReadToEndAsync();
            p.WaitForExit();
            return new Result(p.ExitCode, stdout.Result, stderr.Result);
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            return new Result(-1, "", ex.Message); // tool not installed
        }
    }
}

/// <summary>
/// Runs a Bindery target of the integration project with <c>dotnet msbuild</c>, so the CLI sees the same
/// sources, references and Engine as the build. The response file goes to a temporary directory: with
/// <c>--dry-run</c> nothing is written inside the project.
/// </summary>
public static class ProjectTargets
{
    public static int Run(CliOptions options, string target, IEnumerable<string> engineArgs)
    {
        string project = options.ResolveProject();
        string framework = options.Framework ?? DefaultFramework(project, options.Platform);
        string temp = Path.Combine(Path.GetTempPath(), "bindery-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var args = new List<string>
            {
                "msbuild", project, "-nologo", "-verbosity:" + (options.Verbose ? "normal" : "minimal"), "-t:" + target,
                "-p:TargetFramework=" + framework, "-p:Configuration=" + options.Configuration,
                "-p:BinderyResponseFile=" + Path.Combine(temp, "bindery.rsp"),
                "-p:BinderyCliArgs=" + string.Join(" ", engineArgs.Select(Quote)).Replace(";", "%3B"),
            };
            bool restored = File.Exists(Path.Combine(Path.GetDirectoryName(project)!, "obj", "project.assets.json"));
            if (options.DryRun)
            {
                // Nothing may be written: no restore, no build of referenced projects, no stamp cleanup.
                if (!restored) throw new ArgumentException($"{Path.GetFileName(project)} is not restored: run 'dotnet restore' before --dry-run");
                args.AddRange(["-p:BuildProjectReferences=false", "-p:BinderyDryRun=true"]);
            }
            else if (!restored) args.Insert(2, "-restore");
            var result = Tool.Run("dotnet", args, Path.GetDirectoryName(project));
            Console.Write(result.Output);
            Console.Error.Write(result.Error);
            return result.ExitCode == 0 ? 0 : 1;
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    /// <summary>The iOS target on macOS, otherwise the first one; <c>--platform</c> picks among them.</summary>
    public static string DefaultFramework(string project, string? platform)
    {
        var result = Tool.Run("dotnet", ["msbuild", project, "-nologo", "-getProperty:TargetFrameworks", "-getProperty:TargetFramework"]);
        var tfms = result.Output.Split([';', '\n', '\r', '"', ',', ':', '{', '}', ' '], StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.StartsWith("net", StringComparison.Ordinal)).Distinct().ToList();
        if (tfms.Count == 0) throw new ArgumentException($"cannot read the target frameworks of {project}: use --framework");
        string? wanted = platform ?? (OperatingSystem.IsMacOS() ? "ios" : null);
        return tfms.FirstOrDefault(t => wanted is not null && t.EndsWith("-" + wanted, StringComparison.Ordinal))
            ?? (platform is not null ? throw new ArgumentException($"{Path.GetFileName(project)} has no {platform} target") : tfms[0]);
    }

    private static string Quote(string s) => s.Contains(' ') ? $"\"{s}\"" : s;
}
