using System.Diagnostics;
using System.IO.Compression;
using Bindery.Engine.Build;
using Bindery.Engine.Generators;

namespace Bindery.Engine.Tests;

public sealed class PlatformItemsTests
{
    [Theory]
    [InlineData(TargetPlatform.Ios, true, false)]
    [InlineData(TargetPlatform.Android, false, true)]
    [InlineData(TargetPlatform.None, false, false)]
    public void GenerationCreatesOnlyTheSelectedNativeProject(TargetPlatform platform, bool ios, bool android)
    {
        var temp = Path.Combine(Path.GetTempPath(), "bindery-generate-" + Guid.NewGuid());
        Directory.CreateDirectory(temp);
        try
        {
            var source = Path.Combine(temp, "Contract.cs");
            File.WriteAllText(source, "using Bindery; [NativeService(\"test\")] public interface ITest { void Run(); }");
            var options = new GenerateOptions
            {
                ProjectDir = temp, PackageId = "Example.Test", RootNamespace = "Example.Test",
                Platform = platform, CSharpOut = Path.Combine(temp, "obj")
            };
            if (ios)
            {
                options.RuntimeResources = Path.Combine(temp, "Bindery.resources");
                Directory.CreateDirectory(Path.Combine(options.RuntimeResources, "BinderyCore.xcframework"));
            }
            if (android)
            {
                options.AndroidCore = Path.Combine(temp, "bindery-core.aar");
                using var aar = ZipFile.Open(options.AndroidCore, ZipArchiveMode.Create);
                using var jar = new ZipArchive(aar.CreateEntry("classes.jar").Open(), ZipArchiveMode.Create);
            }
            options.Sources.Add(source);
            options.References.AddRange(Contracts.References);
            var result = GenerateCommand.GenerateBindings(options);
            Assert.False(result.Diagnostics.HasErrors, string.Join("\n", result.Diagnostics.Items));
            Assert.NotNull(result.Module);
            if (ios) Assert.Single(Directory.GetFiles(options.AppleDir, "project.pbxproj", SearchOption.AllDirectories));
            if (android) Assert.True(File.Exists(Path.Combine(options.AndroidDir, "settings.gradle.kts")));
            Assert.Equal(ios, Directory.Exists(Path.Combine(temp, "native/apple")));
            Assert.Equal(android, Directory.Exists(Path.Combine(temp, "native/android")));
            Assert.NotEmpty(Directory.GetFiles(options.CSharpOut, "*.g.cs"));
            if (platform == TargetPlatform.None) return;

            var handler = Assert.Single(Directory.GetFiles(ios ? options.AppleDir : options.AndroidDir,
                ios ? "*.swift" : "*.kt", SearchOption.AllDirectories),
                file => Path.GetFileName(Path.GetDirectoryName(file)) is "Handlers" or "handlers");
            File.AppendAllText(handler, "// custom implementation");
            var original = File.ReadAllText(handler);
            foreach (var target in new[] { TargetPlatform.None, platform, platform })
            {
                options.Platform = target;
                var rebuild = GenerateCommand.GenerateBindings(options);
                Assert.False(rebuild.Diagnostics.HasErrors, string.Join("\n", rebuild.Diagnostics.Items));
                Assert.Equal(original, File.ReadAllText(handler));
            }
        }
        finally { Directory.Delete(temp, true); }
    }

    [Theory]
    [InlineData("", "net10.0-ios", true, false)]
    [InlineData("", "net10.0-android", false, true)]
    [InlineData("net10.0;net10.0-ios18.0", "net10.0", true, false)]
    [InlineData("net10.0;net10.0-android36.0", "net10.0", false, true)]
    [InlineData("net10.0;net10.0-ios;net10.0-android", "", true, true)]
    [InlineData("net10.0-ios;net10.0-android", "net10.0-ios", true, true)]
    [InlineData("net10.0-ios;net10.0-android", "net10.0-android", true, true)]
    [InlineData("", "net10.0", false, false)]
    public async Task NativeFilesFollowDeclaredFrameworks(string frameworks, string current, bool ios, bool android)
    {
        var root = Path.GetFullPath(Path.Combine(Contracts.GoldenDirectory, "../../.."));
        var temp = Path.Combine(Path.GetTempPath(), "bindery-platform-" + Guid.NewGuid());
        Directory.CreateDirectory(Path.Combine(temp, "native/apple/Handlers"));
        Directory.CreateDirectory(Path.Combine(temp, "native/android/handlers"));
        try
        {
            File.WriteAllText(Path.Combine(temp, "native/apple/Handlers/Test.swift"), "swift");
            File.WriteAllText(Path.Combine(temp, "native/android/handlers/Test.kt"), "kotlin");
            var props = Path.Combine(root, "src/Bindery/MSBuild/build/Bindery.props");
            var targets = Path.Combine(root, "src/Bindery/MSBuild/integration/Bindery.Integration.targets");
            File.WriteAllText(Path.Combine(temp, "test.proj"), $"""
                <Project>
                  <Import Project="{props}" />
                  <PropertyGroup>
                    <TargetFrameworks>{frameworks}</TargetFrameworks>
                    <TargetFramework>{current}</TargetFramework>
                    <DesignTimeBuild>true</DesignTimeBuild>
                  </PropertyGroup>
                  <Import Project="{targets}" />
                  <Target Name="Inspect">
                    <WriteLinesToFile File="visible.txt" Lines="@(None)" Overwrite="true" />
                    <WriteLinesToFile File="inputs.txt" Lines="@(UpToDateCheckInput)" Overwrite="true" />
                    <WriteLinesToFile File="platform.txt" Lines="$(BinderyPlatform)" Overwrite="true" />
                  </Target>
                </Project>
                """);
            using var process = Process.Start(new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = temp,
                ArgumentList = { "msbuild", "test.proj", "-target:Inspect", "-nologo" },
                RedirectStandardOutput = true,
                RedirectStandardError = true
            })!;
            var stdout = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
            var stderr = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
            await process.WaitForExitAsync(TestContext.Current.CancellationToken);
            Assert.True(process.ExitCode == 0, await stdout + await stderr);
            var expected = current switch { "net10.0-ios" => "ios", "net10.0-android" => "android", _ => "none" };
            Assert.Equal(expected, File.ReadAllText(Path.Combine(temp, "platform.txt")).Trim());
            foreach (var file in new[] { "visible.txt", "inputs.txt" })
            {
                var items = File.ReadAllText(Path.Combine(temp, file));
                Assert.Equal(ios, items.Contains("Test.swift"));
                Assert.Equal(android, items.Contains("Test.kt"));
            }
        }
        finally { Directory.Delete(temp, true); }
    }
}
