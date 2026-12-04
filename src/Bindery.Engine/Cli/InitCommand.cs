using Bindery.Engine.Config;
using Bindery.Engine.Generators;
using Bindery.Engine.Util;

namespace Bindery.Engine.Cli;

/// <summary>
/// <c>bindery init</c>: prepares an integration project — <c>bindery.json</c>, the native skeleton and
/// <c>native/.gitignore</c> — and prints what to add to the project file. Existing files are kept
/// (<c>--force</c> rewrites <c>bindery.json</c> only).
/// </summary>
public static class InitCommand
{
    public const string NativeGitignore = """
        # Bindery: rewritten at every build, or extracted from packages
        apple/Generated/
        apple/.bindery/
        android/**/generated/
        android/.bindery/
        # Native build outputs and per-user IDE state
        **/build/
        **/.gradle/
        **/xcuserdata/
        *.xcuserstate

        """;

    public static int Run(CliOptions options)
    {
        string project = options.ResolveProject();
        string dir = Path.GetDirectoryName(project)!;
        var output = new OutputWriter { DryRun = options.DryRun };
        string configPath = Path.Combine(dir, BinderyConfig.FileName);

        if (!File.Exists(configPath) || options.Flags.Contains("--force"))
        {
            var config = new BinderyConfig();
            config.Module.Prefix = options.Value("--prefix");
            config.Module.Name = options.Value("--name");
            output.Write(configPath, config.ToJson());
        }
        bool apple = options.Platform is null or "ios";
        bool android = options.Platform is null or "android";
        output.CreateIfMissing(Path.Combine(dir, "native", ".gitignore"), NativeGitignore);
        if (apple)
        {
            output.CreateIfMissing(Path.Combine(dir, "native", "apple", "Handlers", ".gitkeep"), "");
            output.CreateIfMissing(Path.Combine(dir, "native", "apple", "User.xcconfig"), XcodeProjectGenerator.UserXcconfig());
            output.CreateIfMissing(Path.Combine(dir, "native", "apple", "PrivacyInfo.xcprivacy"), XcodeProjectGenerator.PrivacyManifest());
        }
        if (android) output.CreateIfMissing(Path.Combine(dir, "native", "android", ".gitkeep"), "");

        string verb = options.DryRun ? "would create" : "created";
        foreach (var f in output.Written) Console.WriteLine($"bindery: {verb} {Path.GetRelativePath(dir, f)}");
        if (output.Written.Count == 0) Console.WriteLine("bindery: the project is already initialized");

        var tfms = new List<string> { "net11.0" };
        if (apple) tfms.Add("net11.0-ios");
        if (android) tfms.Add("net11.0-android");
        Console.WriteLine($"""

            Next steps:
              1. In {Path.GetFileName(project)}:
                   <TargetFrameworks>{string.Join(';', tfms)}</TargetFrameworks>
                   <PackageReference Include="Bindery.Runtime" Version="{Program.PackageVersion}" />
                   <PackageReference Include="Bindery.Sdk" Version="{Program.PackageVersion}" PrivateAssets="all" />
              2. Declare a contract: an interface with [NativeService] (Bindery namespace).
              3. Run 'dotnet build' (or 'bindery generate'): the native handlers are created under native/, then owned by you.
              4. Commit bindery.json, native/ and the generated .xcodeproj.
            """);
        return 0;
    }
}
