using Bindery.Engine.Config;
using Bindery.Engine.Native;

namespace Bindery.Engine.Tests;

public sealed class AndroidDependencyTests
{
    private static readonly MavenArtifact Annotation = new("androidx.annotation:annotation", "1.1.0", "annotation.jar");

    [Fact]
    public void OnlyRestoredPackagesSupplyMavenArtifacts()
    {
        var config = new BinderyConfig();
        var map = new Dictionary<string, string> { [Annotation.Id] = "Xamarin.AndroidX.Annotation" };
        var restored = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Assert.False(AndroidDependencies.IsProvided(Annotation, config, restored, map));
        restored["Xamarin.AndroidX.Annotation"] = "1.11.0";
        Assert.True(AndroidDependencies.IsProvided(Annotation, config, restored, map));

        config.Android.PackageMappings[Annotation.Id] = "maven";
        Assert.False(AndroidDependencies.IsProvided(Annotation, config, restored, map));
        config.Android.PackageMappings[Annotation.Id] = "ignore";
        Assert.True(AndroidDependencies.IsProvided(Annotation, config, restored, map));
        config.Android.PackageMappings[Annotation.Id] = "Xamarin.AndroidX.Annotation/1.11.0";
        Assert.True(AndroidDependencies.IsProvided(Annotation, config, restored, map));
        restored["Xamarin.AndroidX.Annotation"] = "1.10.0";
        Assert.Throws<InvalidDataException>(() => AndroidDependencies.IsProvided(Annotation, config, restored, map));
    }
}
