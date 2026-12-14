using Bindery.Engine.Config;
using Bindery.Engine.Native;

namespace Bindery.Engine.Tests;

public sealed class AndroidDependencyTests
{
    private static readonly MavenArtifact Annotation = new("androidx.annotation:annotation", "1.1.0", "annotation.jar");

    [Fact]
    public void MavenRedistributionRequiresAnExplicitSelection()
    {
        var config = new BinderyConfig();
        var map = new Dictionary<string, string> { [Annotation.Id] = "Xamarin.AndroidX.Annotation" };
        var restored = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Assert.Null(AndroidDependencies.Redistribution(Annotation, config, restored, map));

        config.Android.PackageMappings[Annotation.Id] = "maven";
        Assert.True(AndroidDependencies.Redistribution(Annotation, config, restored, map));
        config.Android.PackageMappings.Remove(Annotation.Id);

        var direct = new BinderyConfig.MavenDependency { Coordinate = Annotation.Id + ":1.1.0" };
        config.Android.Dependencies.Add(direct);
        Assert.True(AndroidDependencies.Redistribution(Annotation, config, restored, map));
        direct.Redistribute = false;
        Assert.False(AndroidDependencies.Redistribution(Annotation, config, restored, map));

        restored["Xamarin.AndroidX.Annotation"] = "1.11.0";
        Assert.Null(AndroidDependencies.Redistribution(Annotation, config, restored, map));
        config.Android.PackageMappings[Annotation.Id] = "maven";
        Assert.False(AndroidDependencies.Redistribution(Annotation, config, restored, map));

        config.Android.PackageMappings[Annotation.Id] = "ignore";
        Assert.Null(AndroidDependencies.Redistribution(Annotation, config, restored, map));
        config.Android.Dependencies.Clear();
        config.Android.PackageMappings[Annotation.Id] = "Xamarin.AndroidX.Annotation/1.11.0";
        Assert.Null(AndroidDependencies.Redistribution(Annotation, config, restored, map));
        restored["Xamarin.AndroidX.Annotation"] = "1.10.0";
        Assert.Throws<InvalidDataException>(() => AndroidDependencies.Redistribution(Annotation, config, restored, map));
    }
}
