using Bindery.Engine.Analysis;
using Bindery.Engine.Native;

namespace Bindery.Engine.Build;

/// <summary>Entry points used by the package's MSBuild targets.</summary>
internal static class Commands
{
    internal static int Run(string command, IReadOnlyList<string> args)
    {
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
