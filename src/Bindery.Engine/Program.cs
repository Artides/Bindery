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
        Console.WriteLine(PackageVersion);
        return 0;
    }

    /// <summary>The NuGet version of the Bindery packages built with this Engine.</summary>
    public static string PackageVersion =>
        (System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(Program).Assembly)
            ?.InformationalVersion ?? typeof(Program).Assembly.GetName().Version!.ToString(3)).Split('+')[0];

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
                       [--prefix <service id prefix>] [--name <module>] [--force]
          generate   Generate C#, Swift and Kotlin code from the contracts
          sync       Compare the contracts with git and list what changed
                       [--base <revision>] [--fail-on-breaking]
          add        Add a native dependency:
                       add ios --xcframework <path> [--no-redistribute]
                       add ios --spm <url> --version <v> --product <name>
                       add android --maven <group:artifact:version> [--repository <name>]
                       add android --aar <path> | --jar <path> [--no-redistribute]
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
