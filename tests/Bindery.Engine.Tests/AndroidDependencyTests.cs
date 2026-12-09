using Bindery.Engine.Cli;
using Bindery.Engine.Config;
using Bindery.Engine.Native;

namespace Bindery.Engine.Tests;

/// <summary><c>bindery add android</c> with local libraries, and the Maven → NuGet decisions (offline: no Gradle, no network).</summary>
public sealed class AndroidDependencyTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bindery-android-" + Guid.NewGuid().ToString("N"));

    public AndroidDependencyTests() => Directory.CreateDirectory(_root);
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Project()
    {
        string dir = Path.Combine(_root, "proj");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "Proj.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        return dir;
    }

    private string Vendor(string name)
    {
        string path = Path.Combine(_root, "vendor", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, [0x50, 0x4B, 0x03, 0x04]);
        return path;
    }

    private static MavenComponent C(string id, string version, string repo = "MavenRepo", params string[] dependencies)
    {
        var p = id.Split(':');
        return new MavenComponent(p[0], p[1], version, repo, dependencies);
    }

    [Fact]
    public void AddAndroidCopiesLocalLibrariesAndWritesTheProps()
    {
        string project = Project();
        int exit = AddCommand.Run(CliOptions.Parse(["android", "--project", project, "--aar", Vendor("sdk.aar")], "--maven", "--aar", "--jar", "--repository"));
        Assert.Equal(0, exit);
        exit = AddCommand.Run(CliOptions.Parse(["android", "--project", project, "--jar", Vendor("util.jar"), "--no-redistribute"], "--maven", "--aar", "--jar", "--repository"));
        Assert.Equal(0, exit);

        var config = BinderyConfig.Load(project);
        Assert.Equal(["libs/sdk.aar", "libs/util.jar"], config.Android.Libraries.Select(l => l.Path));
        Assert.Equal([true, false], config.Android.Libraries.Select(l => l.Redistribute));
        Assert.True(File.Exists(Path.Combine(project, "native", "android", "libs", "util.jar")));

        string props = File.ReadAllText(Path.Combine(project, "native", "android", AndroidDependencies.PropsFile));
        Assert.Contains("""<AndroidLibrary Include="$(MSBuildThisFileDirectory)libs/sdk.aar" Bind="false" Pack="true" Visible="false" />""", props);
        Assert.Contains("""<AndroidLibrary Include="$(MSBuildThisFileDirectory)libs/util.jar" Bind="false" Pack="false" Visible="false" />""", props);
    }

    [Fact]
    public void AddAndroidDryRunWritesNothing()
    {
        string project = Project();
        Assert.Equal(0, AddCommand.Run(CliOptions.Parse(["android", "--project", project, "--dry-run", "--aar", Vendor("sdk.aar")], "--maven", "--aar", "--jar", "--repository")));
        Assert.Equal([Path.Combine(project, "Proj.csproj")], Directory.EnumerateFileSystemEntries(project, "*", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData("io.noties.markwon:core")]
    [InlineData("a::1.0")]
    public void AddAndroidRejectsInvalidCoordinates(string coordinate) =>
        Assert.NotEqual(0, AddCommand.Run(CliOptions.Parse(["android", "--project", Project(), "--maven", coordinate], "--maven", "--aar", "--jar", "--repository")));

    [Theory]
    // The highest stable version with the same major: the binding packages are consistent only at their newest.
    [InlineData("1.1.0", "1.1.0.9,1.9.0,1.11.0,2.0.0,1.12.0-rc1", "1.11.0")]
    [InlineData("2.0.1", "2.0.1.5,2.0.1.30", "2.0.1.30")]
    // No package with the same major: the highest stable one.
    [InlineData("3.0", "1.0.0,2.5.1,2.10.0", "2.10.0")]
    [InlineData("1.0", "1.0.0-preview1", null)]
    public void PickVersionPrefersTheNewestCompatibleStableVersion(string java, string available, string? expected) =>
        Assert.Equal(expected, AndroidDependencies.PickVersion(available.Split(','), java));

    [Fact]
    public void DecideReferencesOnlyWhatTheEmbeddedArtifactsDependOnDirectly()
    {
        var config = new BinderyConfig();
        config.Android.Dependencies.Add(new BinderyConfig.MavenDependency { Coordinate = "com.vendor:sdk:1.0" });
        config.Android.PackageMappings["androidx.collection:collection"] = "Xamarin.AndroidX.Collection/1.6.0.1";
        var map = new Dictionary<string, string>
        {
            ["androidx.core:core"] = "Xamarin.AndroidX.Core",
            ["androidx.annotation:annotation"] = "Xamarin.AndroidX.Annotation",
            ["androidx.collection:collection"] = "Xamarin.AndroidX.Collection",
        };
        var components = new[]
        {
            C("com.vendor:sdk", "1.0", "MavenRepo", "com.vendor:internal", "androidx.core:core"),
            C("com.vendor:internal", "1.0", "MavenRepo", "com.vendor:util-jvm"),
            C("com.vendor:util-jvm", "1.0"),
            C("androidx.core:core", "1.13.1", "Google", "androidx.annotation:annotation", "androidx.collection:collection"),
            C("androidx.annotation:annotation", "1.8.0", "Google", "androidx.annotation:annotation-jvm"),
            C("androidx.annotation:annotation-jvm", "1.8.0", "Google"),
            C("androidx.collection:collection", "1.4.0", "Google"),
        };
        var asked = new List<string>();
        var decisions = AndroidDependencies.Decide(components, config, map, (id, java) => { asked.Add(id); return java; });

        // Core is a direct dependency of the SDK; Annotation comes with it; Collection too, but it is named in packageMappings.
        Assert.Equal(["Maven", "Maven", "Maven", "NuGet", "Transitive", "Transitive", "NuGet"], decisions.Select(d => d.GetType().Name));
        Assert.Equal(["Xamarin.AndroidX.Core"], asked);
        string props = AndroidDependencies.Props(config, decisions);
        Assert.Equal(2, props.Split('\n').Count(l => l.Contains("<_BinderyAndroidPackage Include")));
        Assert.Contains("""<_BinderyAndroidPackage Include="Xamarin.AndroidX.Collection" Version="1.6.0.1" />""", props);
        Assert.DoesNotContain("Xamarin.AndroidX.Annotation", props);
    }

    [Fact]
    public void DecideMapsKnownComponentsToNuGetAndHonoursPackageMappings()
    {
        var config = new BinderyConfig();
        config.Android.PackageMappings["com.example:skip"] = "ignore";
        config.Android.PackageMappings["androidx.annotation:annotation"] = "maven";
        config.Android.PackageMappings["com.example:pinned"] = "Example.Pinned/9.9.9";
        config.Android.PackageMappings["com.example:mapped"] = "Example.Mapped";
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["androidx.annotation:annotation"] = "Xamarin.AndroidX.Annotation",
            ["androidx.core:core"] = "Xamarin.AndroidX.Core",
        };
        var components = new[]
        {
            C("com.example:skip", "1.0"), C("androidx.annotation:annotation", "1.1.0", "Google"), C("com.example:pinned", "1.0"),
            C("com.example:mapped", "4.2"), C("androidx.core:core", "1.13.1", "Google"), C("io.noties.markwon:core", "4.6.2"),
        };
        var decisions = AndroidDependencies.Decide(components, config, map, (id, java) => $"{id}@{java}");

        Assert.IsType<AndroidDependencyDecision.Ignored>(decisions[0]);
        Assert.IsType<AndroidDependencyDecision.Maven>(decisions[1]);
        Assert.Equal(("Example.Pinned", "9.9.9"), Package(decisions[2]));
        Assert.Equal(("Example.Mapped", "Example.Mapped@4.2"), Package(decisions[3]));
        Assert.Equal(("Xamarin.AndroidX.Core", "Xamarin.AndroidX.Core@1.13.1"), Package(decisions[4]));
        Assert.IsType<AndroidDependencyDecision.Maven>(decisions[5]);
    }

    [Fact]
    public void DecideFailsWhenAMappedPackageHasNoVersion() =>
        Assert.Throws<InvalidDataException>(() => AndroidDependencies.Decide([C("androidx.core:core", "1.0")], new BinderyConfig(),
            new Dictionary<string, string> { ["androidx.core:core"] = "Xamarin.AndroidX.Core" }, (_, _) => null));

    private static (string, string) Package(AndroidDependencyDecision d) =>
        d is AndroidDependencyDecision.NuGet n ? (n.PackageId, n.PackageVersion) : throw new Xunit.Sdk.XunitException($"{d} is not a NuGet decision");

    [Fact]
    public void PropsWritesOneItemPerDecision()
    {
        var config = new BinderyConfig();
        config.Android.Repositories.Add(new BinderyConfig.MavenRepository { Name = "vendor", Url = "https://maven.example.com/r?a&b" });
        config.Android.Libraries.Add(new BinderyConfig.LocalLibrary { Path = "libs/x.aar" });
        var decisions = new AndroidDependencyDecision[]
        {
            new AndroidDependencyDecision.NuGet(C("androidx.core:core", "1.9.0"), "Xamarin.AndroidX.Core", "1.13.1.5"),
            new AndroidDependencyDecision.NuGet(C("androidx.core:core--ktx", "1.9.0"), "Xamarin.AndroidX.Core", "1.16.0.1"),
            new AndroidDependencyDecision.Maven(C("io.noties.markwon:core", "4.6.2")),
            new AndroidDependencyDecision.Maven(C("androidx.tracing:tracing", "1.0.0", "Google")),
            new AndroidDependencyDecision.Maven(C("com.vendor:sdk--beta", "1.0", "vendor")),
            new AndroidDependencyDecision.Ignored(C("com.example:skip", "1.0")),
        };
        string props = AndroidDependencies.Props(config, decisions);

        // One package item per package, at the highest version any component needs.
        Assert.Single(props.Split('\n'), l => l.Contains("<_BinderyAndroidPackage Include"));
        Assert.Contains("""<_BinderyAndroidPackage Include="Xamarin.AndroidX.Core" Version="1.16.0.1" />""", props);
        // With central package management the references carry no version and the solution's versions win.
        Assert.Contains("""<PackageReference Include="@(_BinderyAndroidPackage)" Condition="'$(ManagePackageVersionsCentrally)' != 'true'" />""", props);
        Assert.Contains("""<PackageReference Include="@(_BinderyAndroidPackage->'%(Identity)')" Version="" Condition="'$(ManagePackageVersionsCentrally)' == 'true'" />""", props);
        Assert.Contains("""<PackageVersion Include="@(_BinderyAndroidPackage)" Exclude="@(PackageVersion)" Condition="'$(ManagePackageVersionsCentrally)' == 'true'" />""", props);
        Assert.Contains("""<AndroidMavenLibrary Include="io.noties.markwon:core" Version="4.6.2" Bind="false" Pack="true" Visible="false" />""", props);
        Assert.Contains("""<AndroidMavenLibrary Include="androidx.tracing:tracing" Version="1.0.0" Repository="Google" Bind="false" Pack="true" Visible="false" />""", props);
        Assert.Contains("""Repository="https://maven.example.com/r?a&amp;b" """, props);
        Assert.Contains("""<AndroidIgnoredJavaDependency Include="com.example:skip:1.0" />""", props);
        Assert.Contains("""<AndroidLibrary Include="$(MSBuildThisFileDirectory)libs/x.aar" Bind="false" Pack="true" Visible="false" />""", props);
        // Valid XML, with "--" kept out of comments.
        var xml = System.Xml.Linq.XDocument.Parse(props);
        Assert.Equal("Project", xml.Root!.Name.LocalName);
    }
}
