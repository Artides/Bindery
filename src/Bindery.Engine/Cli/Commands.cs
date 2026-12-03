using Bindery.Engine.Analysis;

namespace Bindery.Engine.Cli;

/// <summary>User-facing commands (init, sync, add, doctor). Implemented in M3.</summary>
public static class Commands
{
    public static int Run(string command, IReadOnlyList<string> args)
    {
        Console.Error.WriteLine(new Diagnostic(Codes.Usage, Severity.Error, $"unknown command '{command}'. Run 'bindery --help'."));
        return 2;
    }
}
