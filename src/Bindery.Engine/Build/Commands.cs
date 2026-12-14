using Bindery.Engine.Analysis;
using Bindery.Engine.Native;

namespace Bindery.Engine.Build;

/// <summary>Entry points used by the package's MSBuild targets.</summary>
internal static class Commands
{
    internal static int Run(string command, IReadOnlyList<string> args)
    {
        if (command is "build-android-library" or "build-apple-core" or "check-xcode")
            return RunNativeTool(command, args);

        var options = GenerateOptions.Parse(args);
        switch (command)
        {
            case "generate":
                return Program.Report(GenerateCommand.GenerateBindings(options), options.Verbose, options.DryRun);
            case "validate-ios-pack":
                return ValidateIosPack(options.ProjectDir);
            case "android-dependencies":
                try
                {
                    AndroidDependencies.Prepare(options);
                    return 0;
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
                {
                    Console.WriteLine(new Diagnostic(Codes.DependencyResolution, Severity.Error, ex.Message,
                        Path.Combine(options.ProjectDir, Config.BinderyConfig.FileName)));
                    return 1;
                }
            default:
                throw new ArgumentException($"Unknown build engine command '{command}'.");
        }
    }

    private static int RunNativeTool(string command, IReadOnlyList<string> args)
    {
        try
        {
            switch (command, args)
            {
                case ("check-xcode", []):
                    if (Tool.Run("xcodebuild", ["-version"]).ExitCode != 0)
                        throw new InvalidDataException("Xcode is required for the iOS target. Install and select Xcode with xcode-select or DEVELOPER_DIR.");
                    break;
                case ("build-apple-core", [var sourceDirectory, var configuration, var framework]):
                    AppleCore.Build(sourceDirectory, configuration, framework);
                    break;
                case ("build-android-library", [var project, var module, var configuration, var output, var androidSdk, var javaSdk]):
                    Gradle.BuildLibrary(project, module, configuration, output, androidSdk, javaSdk);
                    break;
                default:
                    throw new ArgumentException($"Invalid arguments for '{command}'.");
            }
            return 0;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Console.WriteLine(new Diagnostic(command == "check-xcode" ? Codes.XcodeMissing : Codes.NativeBuildFailed, Severity.Error, ex.Message));
            return 1;
        }
    }

    private static int ValidateIosPack(string projectDir)
    {
        try
        {
            foreach (var framework in Config.BinderyConfig.Load(projectDir).Ios.Frameworks.Where(f => !f.Redistribute))
            {
                var info = XcframeworkInfo.Read(Path.GetFullPath(framework.Path, projectDir));
                if (info.Linkage == AppleLinkage.Static)
                    throw new InvalidDataException($"{info.Name}.xcframework is statically linked into the bridge and cannot be excluded from a NuGet package.");
            }
            return 0;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Console.WriteLine(new Diagnostic(Codes.RedistributedBinary, Severity.Error, ex.Message,
                Path.Combine(projectDir, Config.BinderyConfig.FileName)));
            return 1;
        }
    }
}
