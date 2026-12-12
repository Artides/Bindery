using Bindery.Engine.Config;
using Bindery.Engine.Util;

namespace Bindery.Engine.Tests;

public sealed class ConfigurationTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("bindery-config-").FullName;

    [Fact]
    public void MigratesLegacyOptionsAndPaths()
    {
        string json = """
            {
              "module": {"prefix":"my.api","name":"MyApi"},
              "ios": {
                "minimumVersion":"16.0","linkage":"static",
                "frameworks":[{"path":"Frameworks/Vendor.xcframework","redistribute":false}],
                "swiftPackages":[{"url":"https://example.com/swift","version":"1.0.0","products":["Vendor"]}]
              },
              "android":{
                "minSdk":30,
                "dependencies":[{"coordinate":"com.vendor:sdk:1.0","repository":"vendor","redistribute":false}],
                "libraries":[{"path":"libs/sdk.jar","redistribute":false}],
                "repositories":[{"name":"vendor","url":"https://example.com/maven","authenticated":true}],
                "packageMappings":{"com.vendor:util":"Vendor.Util/2.0.0"}
              }
            }
            """;
        string legacy = Path.Combine(_root, "bindery.json");
        File.WriteAllText(legacy, json);

        Parallel.For(0, 8, _ => BinderyConfig.Load(_root).Initialize(_root, new OutputWriter()));
        var config = BinderyConfig.Load(_root);

        Assert.Equal(json, File.ReadAllText(legacy));
        Assert.Equal("my.api", config.Module.Prefix);
        Assert.Equal("MyApi", config.Module.Name);
        Assert.Equal("16.0", config.Ios.MinimumVersion);
        Assert.Equal("static", config.Ios.Linkage);
        Assert.Equal("native/apple/Frameworks/Vendor.xcframework", config.Ios.Frameworks.Single().Path);
        Assert.False(config.Ios.Frameworks.Single().Redistribute);
        Assert.Equal(["Vendor"], config.Ios.SwiftPackages.Single().Products);
        Assert.Equal(30, config.Android.MinSdk);
        Assert.Equal("com.vendor:sdk:1.0", config.Android.Dependencies.Single().Coordinate);
        Assert.Equal("vendor", config.Android.Dependencies.Single().Repository);
        Assert.False(config.Android.Dependencies.Single().Redistribute);
        Assert.Equal("native/android/libs/sdk.jar", config.Android.Libraries.Single().Path);
        Assert.False(config.Android.Libraries.Single().Redistribute);
        Assert.True(config.Android.Repositories.Single().Authenticated);
        Assert.Equal("Vendor.Util/2.0.0", config.Android.PackageMappings["com.vendor:util"]);
    }

    [Fact]
    public void RejectsUnknownXmlSettings()
    {
        File.WriteAllText(Path.Combine(_root, "Bindery.xml"), "<Bindery><Android MinSDK=\"30\" /></Bindery>");
        Assert.Contains("MinSDK", Assert.Throws<InvalidDataException>(() => BinderyConfig.Load(_root)).Message);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
