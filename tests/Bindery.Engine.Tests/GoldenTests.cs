using Bindery.Engine.Generators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Bindery.Engine.Model;

namespace Bindery.Engine.Tests;

/// <summary>
/// Generated code compared with checked-in files. After an intended generator change, regenerate with
/// <c>BINDERY_UPDATE_GOLDEN=1 dotnet test --project tests/Bindery.Engine.Tests</c> and review the diff.
/// </summary>
public class GoldenTests
{
    private const string Source = """
        namespace Contoso.Golden;
        public enum Mood { Neutral, Happy, Grumpy }
        public sealed record Nested(string Label, decimal? Value);
        public sealed record AllTypes(bool Flag, string Text, int Int32, long Int64, float Single, double Double, decimal Amount,
            Mood Mood, int? MaybeInt, string? MaybeText, int[] Numbers, List<string> Words, IReadOnlyList<Nested> Items,
            Dictionary<string, decimal> Prices, byte[] Blob, System.DateTime When, System.DateTimeOffset WhenOffset, System.Guid Id,
            Nested Child, Nested? MaybeChild);
        [NativeService("golden")]
        public interface IGoldenService
        {
            Task<AllTypes> EchoAsync(AllTypes value, CancellationToken cancellationToken = default);
            Task PingAsync();
            IAsyncEnumerable<int> CountAsync(int to, CancellationToken cancellationToken);
            [MainThread] Task<string?> AskAsync(string question);
            void Mark(string label);
            Nested Describe(AllTypes value);
            [MainThread] int Measure(int width);
        }
        [ManagedService("host")]
        public interface IHostService
        {
            Task<string> GetTokenAsync(string scope, CancellationToken cancellationToken);
            Task LogAsync(string message);
        }
        """;

    private static ModuleModel Module => Contracts.Valid(Source, "Contoso.Golden");

    public static TheoryData<string> Files =>
    [
        "csharp-ios/Bindery.Codec.g.cs", "csharp-ios/Bindery.Services.g.cs", "csharp-ios/Bindery.Registration.g.cs",
        "csharp-none/Bindery.Services.g.cs",
        "csharp-android/Bindery.Codec.g.cs", "csharp-android/Bindery.Services.g.cs", "csharp-android/Bindery.Registration.g.cs",
        "swift/BinderyModels.swift", "swift/BinderyServices.swift", "swift/BinderyRegistration.swift", "swift/Handlers/GoldenService.swift",
        "xcode/ContosoGolden.xcodeproj/project.pbxproj", "xcode/Bindery.xcconfig",
        "kotlin/BinderyModels.kt", "kotlin/BinderyServices.kt", "kotlin/BinderyRegistration.kt", "kotlin/handlers/GoldenService.kt",
        "gradle/settings.gradle.kts", "gradle/build.gradle.kts", "gradle/gradle.properties", "gradle/gradle/wrapper/gradle-wrapper.properties",
        "gradle/bridge/build.gradle.kts", "gradle/bridge/bindery-rules.pro",
    ];

    private static readonly AndroidProjectOptions AndroidOptions = new(
        28, ["com.example:sdk:1.2.3", "files(\"../libs/vendor.aar\")"], [("vendor", "https://maven.example.com/releases", true)]);

    private static IReadOnlyDictionary<string, string> Generate(string group) => group switch
    {
        "csharp-ios" => new CSharpGenerator(Module, TargetPlatform.Ios).Generate(),
        "csharp-none" => new CSharpGenerator(Module, TargetPlatform.None).Generate(),
        "csharp-android" => new CSharpGenerator(Module, TargetPlatform.Android).Generate(),
        "swift" => new Dictionary<string, string>(new SwiftGenerator(Module).Generate())
        {
            ["Handlers/GoldenService.swift"] = SwiftGenerator.ScaffoldHandler(Module.NativeServices.Single()),
        },
        "xcode" => new XcodeProjectGenerator(Module, new AppleProjectOptions("15.0", [], [], true)).Generate(),
        "kotlin" => new Dictionary<string, string>(new KotlinGenerator(Module).Generate())
        {
            ["handlers/GoldenService.kt"] = KotlinGenerator.ScaffoldHandler(Module, Module.NativeServices.Single()),
        },
        "gradle" => new GradleProjectGenerator(Module, AndroidOptions).Generate(),
        _ => throw new ArgumentException(group),
    };

    [Theory]
    [MemberData(nameof(Files))]
    public void MatchesGolden(string file)
    {
        string group = file[..file.IndexOf('/')];
        string name = file[(group.Length + 1)..];
        var generated = Generate(group);
        Assert.True(generated.TryGetValue(name, out var actual), $"{name} not generated; got {string.Join(", ", generated.Keys)}");

        string path = Path.Combine(Contracts.GoldenDirectory, file);
        if (Environment.GetEnvironmentVariable("BINDERY_UPDATE_GOLDEN") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, actual);
            return;
        }
        Assert.True(File.Exists(path), $"missing golden file {path}: run with BINDERY_UPDATE_GOLDEN=1");
        Assert.Equal(File.ReadAllText(path), actual);
    }

    [Fact]
    public void GeneratedCSharpCompiles()
    {
        var parse = new CSharpParseOptions(LanguageVersion.Preview);
        var trees = new List<SyntaxTree> { CSharpSyntaxTree.ParseText("using Bindery;\nusing System.Collections.Generic;\nusing System.Threading;\nusing System.Threading.Tasks;\n" + Source, parse, cancellationToken: TestContext.Current.CancellationToken) };
        trees.AddRange(Generate("csharp-none").Values.Select(code => CSharpSyntaxTree.ParseText(code, parse, cancellationToken: TestContext.Current.CancellationToken)));
        var compilation = CSharpCompilation.Create("Golden", trees, Contracts.References.Select(r => MetadataReference.CreateFromFile(r)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable, allowUnsafe: true));
        var errors = compilation.GetDiagnostics(TestContext.Current.CancellationToken).Where(d => d.Severity >= DiagnosticSeverity.Warning).ToList();
        Assert.True(errors.Count == 0, string.Join("\n", errors));
    }

    [Fact]
    public void GenerationIsDeterministic()
    {
        foreach (var group in new[] { "csharp-ios", "csharp-android", "swift", "xcode", "kotlin", "gradle" })
            Assert.Equal(Generate(group), Generate(group));
    }
}
