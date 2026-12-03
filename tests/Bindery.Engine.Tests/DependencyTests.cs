using System.Buffers.Binary;
using Bindery.Engine.Analysis;
using Bindery.Engine.Cli;
using Bindery.Engine.Config;
using Bindery.Engine.Native;

namespace Bindery.Engine.Tests;

/// <summary>XCFramework inspection, <c>bindery add ios</c>, <c>bindery init</c> and <c>--dry-run</c>.</summary>
public sealed class DependencyTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bindery-deps-" + Guid.NewGuid().ToString("N"));

    public DependencyTests() => Directory.CreateDirectory(_root);
    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>A minimal XCFramework: Info.plist plus one binary per slice with the right magic bytes.</summary>
    private string FakeXcframework(string name, bool dynamic, bool simulator = true, bool privacy = false)
    {
        string path = Path.Combine(_root, "vendor", name + ".xcframework");
        var slices = new List<(string Id, string? Variant)> { ("ios-arm64", null) };
        if (simulator) slices.Add(("ios-arm64-simulator", "simulator"));
        var entries = new System.Text.StringBuilder();
        foreach (var (id, variant) in slices)
        {
            string fw = Path.Combine(path, id, name + ".framework");
            Directory.CreateDirectory(fw);
            byte[] binary;
            if (dynamic)
            {
                binary = new byte[32];
                BinaryPrimitives.WriteUInt32LittleEndian(binary, 0xFEEDFACF);
                BinaryPrimitives.WriteUInt32LittleEndian(binary.AsSpan(12), 6); // MH_DYLIB
            }
            else binary = [.. "!<arch>\n"u8, .. new byte[24]];
            File.WriteAllBytes(Path.Combine(fw, name), binary);
            if (privacy) File.WriteAllText(Path.Combine(fw, "PrivacyInfo.xcprivacy"), "<plist/>");
            entries.Append($"<dict><key>LibraryIdentifier</key><string>{id}</string><key>LibraryPath</key><string>{name}.framework</string>"
                + $"<key>SupportedPlatform</key><string>ios</string>{(variant is null ? "" : $"<key>SupportedPlatformVariant</key><string>{variant}</string>")}</dict>");
        }
        File.WriteAllText(Path.Combine(path, "Info.plist"),
            $"<?xml version=\"1.0\"?><plist version=\"1.0\"><dict><key>AvailableLibraries</key><array>{entries}</array></dict></plist>");
        return path;
    }

    private string Project()
    {
        string dir = Path.Combine(_root, "proj");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "Proj.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        return dir;
    }

    private static string[] Snapshot(string dir) =>
        [.. Directory.EnumerateFileSystemEntries(dir, "*", SearchOption.AllDirectories)
            .Select(f => $"{f}|{(File.Exists(f) ? File.ReadAllText(f) : "")}").Order(StringComparer.Ordinal)];

    [Fact]
    public void ReadsSlicesLinkageAndPrivacyManifest()
    {
        var dynamic = XcframeworkInfo.Read(FakeXcframework("Dyn", dynamic: true, privacy: true));
        Assert.Equal(AppleLinkage.Dynamic, dynamic.Linkage);
        Assert.True(dynamic.HasIosDevice && dynamic.HasIosSimulator && dynamic.HasPrivacyManifest);

        var stat = XcframeworkInfo.Read(FakeXcframework("Stat", dynamic: false, simulator: false));
        Assert.Equal(AppleLinkage.Static, stat.Linkage);
        Assert.False(stat.HasIosSimulator);
        Assert.False(stat.HasPrivacyManifest);
    }

    [Fact]
    public void RejectsWhatIsNotAnXcframework() =>
        Assert.Throws<InvalidDataException>(() => XcframeworkInfo.Read(_root));

    [Fact]
    public void AddIosCopiesFrameworksAndUpdatesTheConfiguration()
    {
        string project = Project();
        string dyn = FakeXcframework("Dyn", dynamic: true, privacy: true);
        string stat = FakeXcframework("Stat", dynamic: false, simulator: false);
        int exit = AddCommand.Run(CliOptions.Parse(["ios", "--project", project, "--xcframework", dyn, "--xcframework", stat, "--no-redistribute",
            "--spm", "https://github.com/apple/swift-numerics", "--version", "1.1.1", "--product", "RealModule"], "--xcframework", "--spm", "--version", "--product"));
        Assert.Equal(0, exit);

        var config = BinderyConfig.Load(project);
        Assert.Equal(["Frameworks/Dyn.xcframework", "Frameworks/Stat.xcframework"], config.Ios.Frameworks.Select(f => f.Path));
        Assert.All(config.Ios.Frameworks, f => Assert.False(f.Redistribute));
        Assert.Equal("RealModule", Assert.Single(Assert.Single(config.Ios.SwiftPackages).Products));
        Assert.True(File.Exists(Path.Combine(project, "native", "apple", "Frameworks", "Stat.xcframework", "ios-arm64", "Stat.framework", "Stat")));
        Assert.Equal(AppleLinkage.Static, XcframeworkInfo.Read(Path.Combine(project, "native", "apple", "Frameworks", "Stat.xcframework")).Linkage);
    }

    [Fact]
    public void AddWarnsAboutMissingSlicesAndPrivacyManifest()
    {
        string project = Project();
        var output = new StringWriter();
        var previous = Console.Out;
        Console.SetOut(output);
        try { AddCommand.Run(CliOptions.Parse(["ios", "--project", project, "--xcframework", FakeXcframework("Stat", dynamic: false, simulator: false)], "--xcframework")); }
        finally { Console.SetOut(previous); }
        Assert.Contains(Codes.MissingSimulatorSlice, output.ToString());
        Assert.Contains(Codes.MissingPrivacyManifest, output.ToString());
    }

    [Fact]
    public void AddAndroidIsNotAvailableYet() =>
        Assert.NotEqual(0, AddCommand.Run(CliOptions.Parse(["android", "--project", Project()])));

    [Fact]
    public void DryRunWritesNothing()
    {
        string project = Project();
        var before = Snapshot(project);
        Assert.Equal(0, InitCommand.Run(CliOptions.Parse(["--project", project, "--dry-run"], "--prefix", "--name")));
        Assert.Equal(0, AddCommand.Run(CliOptions.Parse(["ios", "--project", project, "--dry-run", "--xcframework", FakeXcframework("Dyn", dynamic: true)], "--xcframework")));
        Assert.Equal(before, Snapshot(project));
    }

    [Fact]
    public void InitCreatesTheSkeletonOnceAndKeepsUserFiles()
    {
        string project = Project();
        Assert.Equal(0, InitCommand.Run(CliOptions.Parse(["--project", project, "--prefix", "acme.shop"], "--prefix", "--name")));
        Assert.Equal("acme.shop", BinderyConfig.Load(project).Module.Prefix);
        foreach (var f in new[] { "native/.gitignore", "native/apple/User.xcconfig", "native/apple/PrivacyInfo.xcprivacy", "native/apple/Handlers/.gitkeep", "native/android/.gitkeep" })
            Assert.True(File.Exists(Path.Combine(project, f)), f);

        string user = Path.Combine(project, "native", "apple", "User.xcconfig");
        File.WriteAllText(user, "MINE = 1\n");
        var before = Snapshot(project);
        Assert.Equal(0, InitCommand.Run(CliOptions.Parse(["--project", project], "--prefix", "--name")));
        Assert.Equal(before, Snapshot(project));
    }
}
