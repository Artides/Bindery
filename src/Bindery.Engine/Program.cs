using Bindery.Engine.Analysis;
using Bindery.Engine.Cli;

namespace Bindery.Engine;

public static class Program
{
    public static int Main(string[] args)
    {
        try
        {
            var expanded = ExpandResponseFiles(args).ToList();
            if (expanded.Count == 0 || expanded[0] is "-h" or "--help" or "help")
            {
                Console.WriteLine(Usage);
                return 0;
            }
            string command = expanded[0];
            var rest = expanded.Skip(1).ToList();
            return command switch
            {
                "generate" => RunGenerate(rest),
                "--version" or "version" => Version(),
                _ => Cli.Commands.Run(command, rest),
            };
        }
        catch (ArgumentException ex)
        {
            Console.Error.WriteLine(new Diagnostic(Codes.Usage, Severity.Error, ex.Message));
            return 2;
        }
    }

    private static int Version()
    {
        Console.WriteLine(typeof(Program).Assembly.GetName().Version);
        return 0;
    }

    private static int RunGenerate(IReadOnlyList<string> args)
    {
        var options = GenerateOptions.Parse(args);
        var result = GenerateCommand.Run(options);
        return Report(result, options.Verbose, options.DryRun);
    }

    internal static int Report(GenerateResult result, bool verbose, bool dryRun)
    {
        foreach (var d in result.Diagnostics.Items)
        {
            if (d.Severity == Severity.Info && !verbose) { Console.WriteLine($"bindery: {d.Message}"); continue; }
            Console.WriteLine(d.ToString());
        }
        if (verbose || dryRun)
        {
            foreach (var f in result.Output.Written) Console.WriteLine($"bindery: {(dryRun ? "would write" : "wrote")} {f}");
            foreach (var f in result.Output.Deleted) Console.WriteLine($"bindery: {(dryRun ? "would delete" : "deleted")} {f}");
        }
        return result.Diagnostics.HasErrors ? 1 : 0;
    }

    /// <summary><c>@file</c> arguments are read one argument per line (MSBuild response files).</summary>
    private static IEnumerable<string> ExpandResponseFiles(IEnumerable<string> args)
    {
        foreach (var a in args)
        {
            if (a.StartsWith('@') && File.Exists(a[1..]))
            {
                foreach (var line in File.ReadAllLines(a[1..]))
                    if (line.Trim() is { Length: > 0 } l && !l.StartsWith('#')) yield return l;
            }
            else yield return a;
        }
    }

    public const string Usage = """
        bindery — contract-first native interop for .NET

        Usage: bindery <command> [options]

        Commands:
          init       Create bindery.json and the native project skeleton
          generate   Generate C#, Swift and Kotlin code from the contracts
          sync       Compare the contracts with git and list what changed
          add        Add a native dependency (ios | android)
          doctor     Check SDKs, workloads, Xcode and JDK
          version    Print the version

        Common options:
          --project <path>       Integration project (.csproj or directory)
          --framework <tfm>      Target framework to analyze
          --configuration <c>    Debug or Release
          --platform <p>         ios | android
          --output <dir>         Output directory
          --dry-run              Show what would change without writing files
          --verbose              Detailed output
        """;
}
