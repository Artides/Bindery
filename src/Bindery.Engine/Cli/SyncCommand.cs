using Bindery.Engine.Analysis;
using Bindery.Engine.Config;
using Bindery.Engine.Generators;
using Bindery.Engine.Model;
using Bindery.Engine.Sync;

namespace Bindery.Engine.Cli;

/// <summary>
/// <c>bindery sync</c>: compares the contracts with a git revision (default HEAD) and lists what changed,
/// the breaking changes and the native handlers to update. Git is the only versioning: no snapshot file.
/// Writes nothing, except the report file requested with <c>--output</c>.
/// </summary>
public static class SyncCommand
{
    /// <summary>CLI entry: runs the BinderyCliSync target, which calls back <see cref="RunInternal"/>.</summary>
    public static int Run(IReadOnlyList<string> args)
    {
        var o = CliOptions.Parse(args, "--base");
        var engineArgs = new List<string>();
        if (o.Value("--base") is { } rev) engineArgs.AddRange(["--base", rev]);
        if (o.Flags.Contains("--fail-on-breaking")) engineArgs.Add("--fail-on-breaking");
        if (o.Output is not null) engineArgs.AddRange(["--report", Path.GetFullPath(o.Output)]);
        return ProjectTargets.Run(o, "BinderyCliSync", engineArgs);
    }

    /// <summary>Called by MSBuild with the project's sources and references.</summary>
    public static int RunInternal(IReadOnlyList<string> args)
    {
        string revision = "HEAD";
        bool failOnBreaking = false;
        string? reportFile = null;
        var rest = new List<string>();
        for (int i = 0; i < args.Count; i++)
        {
            if (args[i] == "--base" && i + 1 < args.Count) revision = args[++i];
            else if (args[i] == "--fail-on-breaking") failOnBreaking = true;
            else if (args[i] == "--report" && i + 1 < args.Count) reportFile = args[++i];
            else rest.Add(args[i]);
        }
        var o = GenerateOptions.Parse(rest);
        var result = Compare(o, revision);
        foreach (var d in result.Diagnostics.Items.Where(d => d.Severity != Severity.Info)) Console.WriteLine(d);
        if (result.Changes is null) return 1;
        string report = Report(result, o.ProjectDir);
        Console.WriteLine(report);
        if (reportFile is not null) File.WriteAllText(reportFile, report + "\n");
        return result.Diagnostics.HasErrors || (failOnBreaking && result.Changes.Any(c => c.Breaking)) ? 1 : 0;
    }

    public sealed record SyncResult(string Revision, IReadOnlyList<ContractChange>? Changes, DiagnosticBag Diagnostics);

    public static SyncResult Compare(GenerateOptions options, string revision)
    {
        var diagnostics = new DiagnosticBag();
        BinderyConfig config = BinderyConfig.Load(options.ProjectDir);

        var currentInput = new AnalysisInput(options.PackageId, config.Module.Prefix, config.Module.Name, options.RootNamespace,
            options.Sources.Where(s => options.CSharpOut is null || !s.StartsWith(options.CSharpOut, StringComparison.Ordinal)).ToList(), options.References, options.Defines, options.Nullable);
        var current = new ContractAnalyzer(diagnostics).Analyze(currentInput);
        if (current is null || diagnostics.HasErrors) return new SyncResult(revision, null, diagnostics);

        var git = Git.Snapshot(options.ProjectDir, revision);
        if (git.Error is not null)
        {
            diagnostics.Add(new Diagnostic(Codes.GitUnavailable, Severity.Error, git.Error));
            return new SyncResult(revision, null, diagnostics);
        }
        BinderyConfig baseConfig = git.Config ?? new BinderyConfig();
        var baseInput = currentInput with
        {
            PrefixOverride = baseConfig.Module.Prefix,
            ModuleNameOverride = baseConfig.Module.Name,
            // Files MSBuild generates under obj/ (global usings, assembly info) are not in git: reuse them.
            SourceFiles = currentInput.SourceFiles.Where(f => IsBuildGenerated(f, options.ProjectDir)).ToList(),
            InMemorySources = git.Sources,
        };
        var baseDiagnostics = new DiagnosticBag();
        var before = new ContractAnalyzer(baseDiagnostics).Analyze(baseInput);
        if (before is null || baseDiagnostics.HasErrors)
        {
            diagnostics.Add(new Diagnostic(Codes.GitUnavailable, Severity.Error,
                $"the contracts at {git.Revision} do not analyze cleanly: {string.Join("; ", baseDiagnostics.Items.Where(d => d.Severity == Severity.Error).Select(d => d.Message).Take(3))}"));
            return new SyncResult(git.Revision, null, diagnostics);
        }
        var changes = ContractDiff.Compare(before, current);
        foreach (var c in changes.Where(c => c.Breaking))
            diagnostics.Add(new Diagnostic(Codes.BreakingChange, Severity.Warning, $"breaking change since {git.Revision}: {c.Subject} ({c.Detail})"));
        return new SyncResult(git.Revision, changes, diagnostics);
    }

    private static bool IsBuildGenerated(string file, string projectDir)
    {
        string relative = Path.GetRelativePath(projectDir, file).Replace('\\', '/');
        return relative.StartsWith("obj/", StringComparison.Ordinal) || relative.StartsWith("../", StringComparison.Ordinal) || Path.IsPathRooted(relative);
    }

    public static string Report(SyncResult result, string projectDir)
    {
        var changes = result.Changes!;
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"bindery sync: contracts compared with {result.Revision}");
        if (changes.Count == 0)
        {
            sb.AppendLine("  no changes");
            return sb.ToString();
        }
        foreach (var c in changes) sb.AppendLine("  " + c);

        var handlers = changes.Where(c => c.Handler is not null).GroupBy(c => c.Handler!.Id).ToList();
        if (handlers.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Handlers to update:");
            foreach (var g in handlers)
            {
                var service = g.First().Handler!;
                string file = Path.Combine("native", "apple", "Handlers", SwiftGenerator.HandlerName(service) + ".swift");
                string state = File.Exists(Path.Combine(projectDir, file)) ? "" : " (created at the next build)";
                sb.AppendLine($"  {file}{state} — {service.BaseName}Protocol:");
                foreach (var c in g) sb.AppendLine($"    {(c.Kind switch { ChangeKind.Added => "implement", ChangeKind.Removed => "remove", _ => "update" })} {c.Subject.Split('.').Last()}");
            }
        }
        int breaking = changes.Count(c => c.Breaking);
        sb.AppendLine();
        sb.Append($"{changes.Count} change(s), {breaking} breaking.");
        return sb.ToString();
    }
}

/// <summary>Reads the contracts of a project at a git revision, without touching the working tree.</summary>
public static class Git
{
    public sealed record Result(string Revision, Dictionary<string, string> Sources, BinderyConfig? Config, string? Error);

    public static Result Snapshot(string projectDir, string revision)
    {
        var top = Tool.Run("git", ["rev-parse", "--show-toplevel"], projectDir);
        if (top.ExitCode != 0)
            return new Result(revision, [], null, top.ExitCode == -1 ? "git is not installed" : $"{projectDir} is not in a git repository");
        string root = top.Output.Trim();
        var resolved = Tool.Run("git", ["rev-parse", "--short", "--verify", revision + "^{commit}"], projectDir);
        if (resolved.ExitCode != 0) return new Result(revision, [], null, $"git revision '{revision}' not found");
        string hash = resolved.Output.Trim();
        string label = revision.StartsWith(hash, StringComparison.OrdinalIgnoreCase) ? hash : $"{revision} ({hash})";

        // Ask git for the prefix: the toplevel it prints may differ from projectDir through symlinks (/var vs /private/var).
        string prefix = Tool.Run("git", ["rev-parse", "--show-prefix"], projectDir).Output.Trim();
        var files = Tool.Run("git", ["ls-tree", "-r", "--name-only", revision, "--", prefix == "" ? "." : prefix], root);
        var sources = new Dictionary<string, string>(StringComparer.Ordinal);
        BinderyConfig? config = null;
        foreach (var file in files.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string relative = file[prefix.Length..];
            bool isConfig = relative == BinderyConfig.FileName;
            if (!isConfig && (!file.EndsWith(".cs", StringComparison.Ordinal) || relative.StartsWith("obj/") || relative.StartsWith("bin/") || relative.StartsWith("native/")))
                continue;
            var show = Tool.Run("git", ["show", $"{revision}:{file}"], root);
            if (show.ExitCode != 0) continue;
            if (isConfig)
            {
                string temp = Path.Combine(Path.GetTempPath(), "bindery-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(temp);
                try { File.WriteAllText(Path.Combine(temp, BinderyConfig.FileName), show.Output); config = BinderyConfig.Load(temp); }
                catch (InvalidDataException) { }
                finally { Directory.Delete(temp, true); }
            }
            else sources[Path.Combine(root, file)] = show.Output;
        }
        return new Result(label, sources, config, null);
    }
}
