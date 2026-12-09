using Bindery.Engine.Analysis;
using Bindery.Engine.Model;

namespace Bindery.Engine.Tests;

public class AnalyzerTests
{
    private static void ExpectError(string code, string source)
    {
        var (_, bag) = Contracts.Analyze(source);
        Assert.True(bag.Items.Any(d => d.Code == code && d.Severity == Severity.Error),
            $"expected {code}, got:\n{string.Join("\n", bag.Items)}");
    }

    [Theory]
    [InlineData("Task<object> GetAsync();")]
    [InlineData("Task<System.IntPtr> GetAsync();")]
    [InlineData("Task<Dictionary<int, string>> GetAsync();")]
    [InlineData("Task SetAsync(System.Action callback);")]
    [InlineData("Task<System.TimeSpan> GetAsync();")]
    public void UnsupportedTypesAreBND1001(string member) =>
        ExpectError(Codes.UnsupportedType, $"[NativeService(\"s\")] public interface IS {{ {member} }}");

    [Theory]
    [InlineData("NativeService", "ValueTask DoAsync();")]
    [InlineData("NativeService", "ValueTask<int> GetAsync();")]
    [InlineData("ManagedService", "int Get();")]
    [InlineData("ManagedService", "void Do();")]
    public void UnsupportedSynchronousShapesAreBND1003(string kind, string member) =>
        ExpectError(Codes.SynchronousMethod, $"[{kind}(\"s\")] public interface IS {{ {member} }}");

    [Fact]
    public void NativeMethodsReturningVoidOrAValueAreSynchronous()
    {
        var service = Contracts.Valid("[NativeService(\"s\")] public interface IS { void Do(int x); [MainThread] string? Get(); Task RunAsync(); }").Services.Single();
        Assert.Equal([true, true, false], service.Methods.Select(m => m.Synchronous));
        Assert.Equal([MethodKind.Void, MethodKind.Value, MethodKind.Void], service.Methods.Select(m => m.Kind));
        Assert.True(service.Methods[1].MainThread);
    }

    [Fact]
    public void SynchronousMethodsCannotBeCancelled() =>
        ExpectError(Codes.SynchronousCancellation, "[NativeService(\"s\")] public interface IS { void Do(CancellationToken ct); }");

    [Fact]
    public void CancellationTokenMustBeLast() =>
        ExpectError(Codes.CancellationTokenPosition, "[NativeService(\"s\")] public interface IS { Task DoAsync(CancellationToken ct, int x); }");

    [Fact]
    public void OverloadsAreBND1005() =>
        ExpectError(Codes.DuplicateMethod, "[NativeService(\"s\")] public interface IS { Task DoAsync(); Task DoAsync(int x); }");

    [Fact]
    public void PropertiesAreBND1010() =>
        ExpectError(Codes.NonMethodMember, "[NativeService(\"s\")] public interface IS { int Value { get; } }");

    [Fact]
    public void ManagedStreamsAreBND1008() =>
        ExpectError(Codes.ManagedStream, "[ManagedService(\"s\")] public interface IS { IAsyncEnumerable<int> TicksAsync(); }");

    [Fact]
    public void DtoInheritanceIsBND1006() =>
        ExpectError(Codes.InvalidDto, "public record A(int X); public record B(int X, int Y) : A(X); [NativeService(\"s\")] public interface IS { Task<B> GetAsync(); }");

    [Fact]
    public void FlagsEnumsAreBND1013() =>
        ExpectError(Codes.FlagsEnum, "[System.Flags] public enum F { A = 1, B = 2 } [NativeService(\"s\")] public interface IS { Task<F> GetAsync(); }");

    [Fact]
    public void DuplicateServiceIdsAreBND1009() =>
        ExpectError(Codes.DuplicateService, "[NativeService(\"s\")] public interface IA { Task DoAsync(); } [NativeService(\"s\")] public interface IB { Task DoAsync(); }");

    [Fact]
    public void InvalidNamesAreBND1011() =>
        ExpectError(Codes.InvalidName, "[NativeService(\"has space\")] public interface IS { Task DoAsync(); }");

    [Fact]
    public void DisabledNullableIsAWarning()
    {
        var (_, bag) = Contracts.Analyze("[NativeService(\"s\")] public interface IS { Task DoAsync(); }", nullable: false);
        Assert.Contains(bag.Items, d => d.Code == Codes.NullableDisabled && d.Severity == Severity.Warning);
        Assert.False(bag.HasErrors);
    }

    [Fact]
    public void DiagnosticsCarrySourceLocations()
    {
        var (_, bag) = Contracts.Analyze("[NativeService(\"s\")] public interface IS {\n  ValueTask GetAsync();\n}");
        var d = Assert.Single(bag.Items, d => d.Code == Codes.SynchronousMethod);
        Assert.Equal("/contracts/Contracts.cs", d.File);
        Assert.True(d.Line > 0);
        Assert.Matches(@"^/contracts/Contracts\.cs\(\d+,\d+\): error BND1003: ", d.ToString());
    }

    [Fact]
    public void BuildsTheModel()
    {
        var m = Contracts.Valid("""
            namespace Contoso.Test;
            public enum Mood { Neutral, Happy }
            public sealed record Item(string Name, decimal? Price, List<Mood> Moods);
            [NativeService("store")]
            public interface IStoreService
            {
                Task<Item?> FindAsync(string name, CancellationToken cancellationToken = default);
                IAsyncEnumerable<Item> WatchAsync(CancellationToken cancellationToken);
                [MainThread] Task ShowAsync(Item item);
            }
            """);
        Assert.Equal("contoso.test", m.Prefix);
        Assert.Equal("ContosoTest", m.ModuleName);
        var s = Assert.Single(m.Services);
        Assert.Equal((ServiceKind.Native, "contoso.test/store"), (s.Kind, s.Id));
        Assert.Equal(["find", "watch", "show"], s.Methods.Select(x => x.Id));
        var find = s.Methods[0];
        Assert.True(find.HasCancellationToken);
        Assert.True(find.Result!.Nullable);
        Assert.Equal(MethodKind.Stream, s.Methods[1].Kind);
        Assert.True(s.Methods[2].MainThread);
        Assert.Single(m.Dtos);
        Assert.Single(m.Enums);
    }

    [Fact]
    public void MissingRuntimeIsBND2002()
    {
        var bag = new DiagnosticBag();
        var input = new AnalysisInput("X", null, null, "X", [], [], [], true,
            new Dictionary<string, string> { ["/a.cs"] = "public interface IS {}" });
        Assert.Null(new ContractAnalyzer(bag).Analyze(input));
        Assert.Contains(bag.Items, d => d.Code == Codes.RuntimeNotFound);
    }
}
