using System.Reflection;
using Bindery.Engine.Analysis;
using Bindery.Engine.Model;

namespace Bindery.Engine.Tests;

/// <summary>Analyzes contract source text in memory, against the real Bindery.Runtime attributes.</summary>
internal static class Contracts
{
    public static readonly string[] References =
    [
        .. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p) is var f && (f.StartsWith("System.", StringComparison.Ordinal) || f.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal) || f is "netstandard.dll" or "mscorlib.dll")),
        typeof(Bindery.NativeServiceAttribute).Assembly.Location,
    ];

    public static (ModuleModel? Module, DiagnosticBag Diagnostics) Analyze(string source, string packageId = "Contoso.Test", bool nullable = true)
    {
        var bag = new DiagnosticBag();
        var input = new AnalysisInput(packageId, null, null, packageId, [], References, [], nullable,
            new Dictionary<string, string> { ["/contracts/Contracts.cs"] = "using Bindery;\nusing System.Collections.Generic;\nusing System.Threading;\nusing System.Threading.Tasks;\n" + source });
        return (new ContractAnalyzer(bag).Analyze(input), bag);
    }

    public static ModuleModel Valid(string source, string packageId = "Contoso.Test")
    {
        var (module, bag) = Analyze(source, packageId);
        Assert.False(bag.HasErrors, string.Join("\n", bag.Items));
        return module!;
    }

    public static string GoldenDirectory => typeof(Contracts).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(a => a.Key == "GoldenDirectory").Value!;
}
