using Bindery.Engine.Analysis;
using Bindery.Engine.Cli;

namespace Bindery.Engine.Tests;

public class DoctorTests
{
    private sealed class FakeProbe : IDoctorProbe
    {
        public bool IsMacOS { get; set; } = true;
        public Dictionary<string, Tool.Result> Commands { get; } = new()
        {
            ["dotnet --version"] = new(0, "11.0.100\n", ""),
            ["dotnet --list-sdks"] = new(0, "11.0.100 [/dn/sdk]\n", ""),
            ["dotnet workload list"] = new(0, "Installed Workload Id  Manifest\n----\nandroid  37.2\nios      27.2\n", ""),
            ["xcodebuild -version"] = new(0, "Xcode 27.2\nBuild version 27B52\n", ""),
            ["xcode-select -p"] = new(0, "/Applications/Xcode.app/Contents/Developer\n", ""),
            ["java -version"] = new(0, "", "openjdk version \"21.0.10\" 2026-01-20 LTS\n"),
            ["git --version"] = new(0, "git version 2.54.0\n", ""),
        };
        public Dictionary<string, string> Env { get; } = new() { ["HOME"] = "/home/u" };
        public HashSet<string> Dirs { get; } = ["/home/u/Library/Android/sdk/platform-tools"];
        public Dictionary<string, string> Files { get; } = [];
        public Dictionary<string, string[]> Listings { get; } = new()
        {
            ["/dn/packs|Microsoft.iOS.Sdk.net11.0_*"] = ["/dn/packs/Microsoft.iOS.Sdk.net11.0_27.2"],
            ["/dn/packs/Microsoft.iOS.Sdk.net11.0_27.2|*"] = ["/dn/packs/Microsoft.iOS.Sdk.net11.0_27.2/27.2.1"],
        };

        public FakeProbe() => Files["/dn/packs/Microsoft.iOS.Sdk.net11.0_27.2/27.2.1/Versions.plist"] = Plist("RecommendedXcodeVersion", "27.2");

        public Tool.Result Run(string file, params string[] args) =>
            Commands.TryGetValue(string.Join(' ', [file, .. args]), out var r) ? r : new Tool.Result(-1, "", "not found");
        public string? Environment(string name) => Env.GetValueOrDefault(name);
        public bool DirectoryExists(string path) => Dirs.Contains(path);
        public bool FileExists(string path) => Files.ContainsKey(path);
        public string ReadFile(string path) => Files[path];
        public IEnumerable<string> Directories(string path, string pattern) => Listings.GetValueOrDefault($"{path}|{pattern}") ?? [];
    }

    private static string Plist(string key, string value) =>
        $"<?xml version=\"1.0\"?><plist version=\"1.0\"><dict><key>{key}</key><string>{value}</string></dict></plist>";

    private static IEnumerable<string> Codes_(FakeProbe p, string? platform = null) =>
        DoctorCommand.Diagnose(p, platform).Where(c => c.Problem is not null).Select(c => c.Problem!.Code);

    [Fact]
    public void HealthyMachineHasNoProblems() => Assert.Empty(Codes_(new FakeProbe()));

    [Fact]
    public void MissingXcodeIsBND5002()
    {
        var p = new FakeProbe();
        p.Commands.Remove("xcodebuild -version");
        Assert.Equal([Codes.XcodeMissing], Codes_(p));
    }

    [Fact]
    public void WrongXcodeIsBND5006AndPointsToTheRightOne()
    {
        var p = new FakeProbe();
        p.Commands["xcodebuild -version"] = new(0, "Xcode 27.1\n", "");
        p.Listings["/Applications|Xcode*.app"] = ["/Applications/Xcode.app", "/Applications/Xcode_27.2.app"];
        p.Files["/Applications/Xcode.app/Contents/version.plist"] = Plist("CFBundleShortVersionString", "27.1");
        p.Files["/Applications/Xcode_27.2.app/Contents/version.plist"] = Plist("CFBundleShortVersionString", "27.2");
        var problem = DoctorCommand.Diagnose(p, "ios").Single(c => c.Problem is not null).Problem!;
        Assert.Equal(Codes.XcodeVersion, problem.Code);
        Assert.Contains("DEVELOPER_DIR=/Applications/Xcode_27.2.app/Contents/Developer", problem.Message);
    }

    [Fact]
    public void MissingWorkloadIsBND5003()
    {
        var p = new FakeProbe();
        p.Commands["dotnet workload list"] = new(0, "android 37.2\n", "");
        Assert.Equal([Codes.WorkloadMissing], Codes_(p));
        Assert.Empty(Codes_(p, "android"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("java version \"1.8.0_402\"")]
    [InlineData("openjdk version \"11.0.2\"")]
    public void MissingOrOldJdkIsBND5004(string? banner)
    {
        var p = new FakeProbe();
        if (banner is null) p.Commands.Remove("java -version");
        else p.Commands["java -version"] = new(0, "", banner);
        Assert.Equal([Codes.JdkMissing], Codes_(p));
        Assert.Empty(Codes_(p, "ios"));
    }

    [Fact]
    public void JavaHomeIsPreferred()
    {
        var p = new FakeProbe();
        p.Commands.Remove("java -version");
        p.Env["JAVA_HOME"] = "/jdk";
        p.Commands["/jdk/bin/java -version"] = new(0, "", "openjdk version \"17.0.1\"");
        Assert.Empty(Codes_(p));
    }

    [Fact]
    public void MissingAndroidSdkIsBND5005()
    {
        var p = new FakeProbe();
        p.Dirs.Clear();
        Assert.Equal([Codes.AndroidSdkMissing], Codes_(p));
        p.Env["ANDROID_HOME"] = "/sdk";
        p.Dirs.Add("/sdk/build-tools");
        Assert.Empty(Codes_(p));
    }

    [Fact]
    public void IosOffMacIsOnlyAWarning()
    {
        var p = new FakeProbe { IsMacOS = false };
        var xcode = DoctorCommand.Diagnose(p, null).Single(c => c.Name == "Xcode");
        Assert.Equal(Severity.Warning, xcode.Problem!.Severity);
        Assert.DoesNotContain(DoctorCommand.Diagnose(p, null), c => c.Name == "workload" && c.Detail.StartsWith("ios"));
    }
}
