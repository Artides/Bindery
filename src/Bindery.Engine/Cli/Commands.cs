using Bindery.Engine.Analysis;

namespace Bindery.Engine.Cli;

/// <summary>User-facing commands (§M3). <c>generate</c> and <c>sync</c> also have an internal form, run by MSBuild.</summary>
public static class Commands
{
    public static int Run(string command, IReadOnlyList<string> args) => command switch
    {
        "init" => InitCommand.Run(CliOptions.Parse(args, "--prefix", "--name")),
        "add" => AddCommand.Run(CliOptions.Parse(args, "--xcframework", "--spm", "--version", "--product", "--maven", "--aar", "--jar", "--repository")),
        "doctor" => DoctorCommand.Run(CliOptions.Parse(args), new SystemProbe()),
        "sync" => IsInternal(args) ? SyncCommand.RunInternal(args) : SyncCommand.Run(args),
        "generate" => RunGenerate(args),
        _ => Fail($"unknown command '{command}'. Run 'bindery --help'."),
    };

    /// <summary>MSBuild passes the project through a response file with <c>--project-dir</c>.</summary>
    public static bool IsInternal(IReadOnlyList<string> args) =>
        args.Any(a => a == "--project-dir" || a.StartsWith("--project-dir=", StringComparison.Ordinal));

    private static int RunGenerate(IReadOnlyList<string> args)
    {
        if (IsInternal(args))
        {
            var options = GenerateOptions.Parse(args);
            return Program.Report(GenerateCommand.GenerateBindings(options), options.Verbose, options.DryRun);
        }
        var o = CliOptions.Parse(args);
        var engineArgs = new List<string>();
        if (o.DryRun) engineArgs.Add("--dry-run");
        if (o.Verbose) engineArgs.Add("--verbose");
        if (o.Output is not null) engineArgs.AddRange(["--csharp-out", Path.GetFullPath(o.Output)]);
        return ProjectTargets.Run(o, "BinderyCliGenerate", engineArgs);
    }

    internal static int Fail(string message, string code = Codes.Usage)
    {
        Console.Error.WriteLine(new Diagnostic(code, Severity.Error, message));
        return 2;
    }
}
