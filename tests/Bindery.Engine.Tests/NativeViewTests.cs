using Bindery.Engine.Analysis;
using Bindery.Engine.Generators;
using Bindery.Engine.Model;

namespace Bindery.Engine.Tests;

public sealed class NativeViewTests
{
    [Fact]
    public void DirectResultUsesTheNativeReplyOnBothPlatforms()
    {
        var model = Contracts.Valid("""
            [NativeService("panels")]
            public interface IPanels
            {
                [MainThread] Task<NativeView> CreateAsync(CancellationToken cancellationToken);
            }
            """);
        var service = Assert.Single(model.NativeServices);
        var method = Assert.Single(service.Methods);
        Assert.Equal(new TypeRef(TypeKind.NativeView), method.Result);
        Assert.True(method.MainThread);
        Assert.Empty(model.Dtos);

        var swift = new SwiftGenerator(model).Generate()["BinderyServices.swift"];
        Assert.Contains("import UIKit", swift);
        Assert.Contains("@MainActor func create() async throws -> UIKit.UIView", swift);
        Assert.Contains("return .nativeView(BinderyView(try await handler.create()))", swift);
        Assert.Contains("import UIKit", SwiftGenerator.ScaffoldHandler(service));

        var kotlin = new KotlinGenerator(model).Generate()["BinderyServices.kt"];
        Assert.Contains("suspend fun create(): android.view.View", kotlin);
        Assert.Contains("BinderyReply.NativeView(withContext(Dispatchers.Main.immediate) { handler.create() })", kotlin);

        foreach (var platform in new[] { TargetPlatform.Ios, TargetPlatform.Android })
        {
            var csharp = new CSharpGenerator(model, platform).Generate()["Bindery.Services.g.cs"];
            Assert.Contains("Task<global::Bindery.NativeView>", csharp);
            Assert.Contains("InvokeNativeViewAsync(ServiceId, \"create\", null, cancellationToken)", csharp);
        }
    }

    [Theory]
    [InlineData("[NativeService(\"s\")] public interface IS { Task<NativeView?> GetAsync(); }")]
    [InlineData("[NativeService(\"s\")] public interface IS { Task<List<NativeView>> GetAsync(); }")]
    [InlineData("[NativeService(\"s\")] public interface IS { IAsyncEnumerable<NativeView> GetAsync(); }")]
    [InlineData("[NativeService(\"s\")] public interface IS { Task PutAsync(NativeView view); }")]
    [InlineData("[ManagedService(\"s\")] public interface IS { Task<NativeView> GetAsync(); }")]
    [InlineData("public sealed record Panel(NativeView View); [NativeService(\"s\")] public interface IS { Task<Panel> GetAsync(); }")]
    public void UnsupportedPositionsAreDiagnosed(string source)
    {
        var (_, diagnostics) = Contracts.Analyze(source);
        Assert.True(diagnostics.HasErrors);
        Assert.Contains(diagnostics.Items, d => d.Code == Codes.UnsupportedType && d.Message.Contains("NativeView"));
    }
}
