using Bindery.Engine.Analysis;
using Bindery.Engine.Cli;
using Bindery.Engine.Sync;

namespace Bindery.Engine.Tests;

public class SyncTests
{
    private const string Base = """
        public enum Color { Red, Green }
        public sealed record Item(string Name, int Count, string? Note);
        [NativeService("shop")]
        public interface IShop
        {
            Task<Item> GetAsync(string id);
            Task<int> CountAsync();
            Task RemoveAsync(string id);
            Task<Color> ColorAsync();
        }
        [ManagedService("host")]
        public interface IHost { Task<string> NameAsync(); }
        """;

    private static IReadOnlyList<ContractChange> Diff(string after) =>
        ContractDiff.Compare(Contracts.Valid(Base), Contracts.Valid(after));

    [Fact]
    public void NoChanges() => Assert.Empty(Diff(Base));

    [Fact]
    public void AddedMethodIsNotBreakingAndNamesTheHandler()
    {
        var c = Assert.Single(Diff(Base.Replace("Task RemoveAsync(string id);", "Task RemoveAsync(string id); Task ClearAsync();")));
        Assert.Equal(ChangeKind.Added, c.Kind);
        Assert.False(c.Breaking);
        Assert.Equal("IShop", c.Handler?.InterfaceName);
    }

    [Fact]
    public void RemovedMethodIsBreaking()
    {
        var c = Assert.Single(Diff(Base.Replace("Task RemoveAsync(string id);", "")));
        Assert.Equal(ChangeKind.Removed, c.Kind);
        Assert.True(c.Breaking);
    }

    [Fact]
    public void ChangedParameterTypeIsBreaking()
    {
        var c = Assert.Single(Diff(Base.Replace("Task RemoveAsync(string id);", "Task RemoveAsync(int id);")));
        Assert.Equal(ChangeKind.Changed, c.Kind);
        Assert.True(c.Breaking);
    }

    [Fact]
    public void AddedCancellationTokenIsNotAWireChange()
    {
        var changes = Diff(Base.Replace("Task<int> CountAsync();", "Task<int> CountAsync(CancellationToken ct);"));
        Assert.All(changes, c => Assert.False(c.Breaking));
    }

    [Fact]
    public void DtoPropertiesBreakOnlyWhenRequired()
    {
        var optional = Assert.Single(Diff(Base.Replace("string? Note)", "string? Note, string? Tag)")));
        Assert.False(optional.Breaking);
        var required = Assert.Single(Diff(Base.Replace("string? Note)", "string? Note, int Stock)")));
        Assert.True(required.Breaking);
        var relaxed = Assert.Single(Diff(Base.Replace("int Count,", "int? Count,")));
        Assert.True(relaxed.Breaking); // old peers cannot read a null Count
    }

    [Fact]
    public void NewEnumMemberIsBreaking() =>
        Assert.True(Assert.Single(Diff(Base.Replace("Red, Green", "Red, Green, Blue"))).Breaking);

    [Fact]
    public void ManagedServiceChangesHaveNoNativeHandler()
    {
        var c = Assert.Single(Diff(Base.Replace("Task<string> NameAsync();", "Task<string> NameAsync(); Task<int> AgeAsync();")));
        Assert.Null(c.Handler);
    }

    [Fact]
    public void RemovedServiceIsBreaking() =>
        Assert.Contains(Diff(Base.Replace("[ManagedService(\"host\")]\npublic interface IHost { Task<string> NameAsync(); }", "")), c => c.Kind == ChangeKind.Removed && c.Breaking);

    /// <summary>End to end against a real git repository: committed contracts vs the working tree.</summary>
    [Fact]
    public void ComparesTheWorkingTreeWithAGitRevision()
    {
        Assert.SkipUnless(Tool.Run("git", ["--version"]).ExitCode == 0, "git not installed");
        string repo = Path.Combine(Path.GetTempPath(), "bindery-sync-" + Guid.NewGuid().ToString("N"));
        string project = Path.Combine(repo, "src", "Shop");
        Directory.CreateDirectory(project);
        try
        {
            const string usings = "using Bindery;\nusing System.Threading;\nusing System.Threading.Tasks;\n";
            string contract = Path.Combine(project, "Contracts.cs");
            File.WriteAllText(contract, usings + Base);
            string handler = Path.Combine(project, "native", "apple", "Handlers", "Shop.swift");
            Directory.CreateDirectory(Path.GetDirectoryName(handler)!);
            File.WriteAllText(handler, "// user code\n");
            Git(repo, "init", "-q");
            Git(repo, "add", ".");
            Git(repo, "-c", "user.name=t", "-c", "user.email=t@example.com", "commit", "-q", "-m", "base");

            File.WriteAllText(contract, usings + Base.Replace("Task RemoveAsync(string id);", "Task ClearAsync();"));
            var o = new GenerateOptions { ProjectDir = project, PackageId = "Contoso.Shop", RootNamespace = "Contoso.Shop" };
            o.Sources.Add(contract);
            o.References.AddRange(Contracts.References);

            var result = SyncCommand.Compare(o, "HEAD");
            Assert.False(result.Diagnostics.HasErrors, string.Join("\n", result.Diagnostics.Items));
            Assert.True(result.Changes!.Count == 2, string.Join("\n", result.Changes));
            Assert.Contains(result.Diagnostics.Items, d => d.Code == Codes.BreakingChange);
            string report = SyncCommand.Report(result, project);
            Assert.Contains("Handlers to update:", report);
            Assert.Contains("implement clear", report);
            Assert.Contains("remove remove", report);
            Assert.Equal("// user code\n", File.ReadAllText(handler));

            var missing = SyncCommand.Compare(o, "no-such-branch");
            Assert.Contains(missing.Diagnostics.Items, d => d.Code == Codes.GitUnavailable);
        }
        finally { Directory.Delete(repo, recursive: true); }
    }

    private static void Git(string dir, params string[] args) =>
        Assert.Equal(0, Tool.Run("git", args, dir).ExitCode);
}
