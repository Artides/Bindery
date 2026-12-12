using System.Buffers.Binary;
using Bindery.Engine.Native;

namespace Bindery.Engine.Tests;

/// <summary>XCFramework inspection.</summary>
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

}
