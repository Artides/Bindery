using Bindery.Engine.Build;
using Bindery.Engine.Util;

namespace Bindery.Engine.Native;

internal static class Gradle
{
    internal static Tool.Result Run(string projectDirectory, string androidSdk, string javaSdk, IEnumerable<string> arguments)
    {
        string java = Path.Combine(javaSdk, "bin", OperatingSystem.IsWindows() ? "java.exe" : "java");
        string wrapper = Path.Combine(projectDirectory, "gradle", "wrapper", "gradle-wrapper.jar");
        var environment = new Dictionary<string, string?>
        {
            ["ANDROID_HOME"] = androidSdk,
            ["ANDROID_SDK_ROOT"] = androidSdk,
            ["JAVA_HOME"] = javaSdk,
        };
        return Tool.Run(java,
            ["-Xmx64m", "-Xms64m", "-classpath", wrapper, "org.gradle.wrapper.GradleWrapperMain", "--console=plain", .. arguments],
            projectDirectory, environment);
    }

    internal static void BuildLibrary(string projectDirectory, string module, string configuration, string buildDirectory, string androidSdk, string javaSdk)
    {
        string initScript = Path.Combine(buildDirectory, "bindery.init.gradle.kts");
        new OutputWriter().Write(initScript, """
            gradle.projectsLoaded {
                val module = startParameter.projectProperties.getValue("binderyModule")
                val output = startParameter.projectProperties.getValue("binderyBuildDirectory")
                rootProject.project(":$module").afterEvaluate {
                    layout.buildDirectory.set(file(output))
                }
            }
            """);

        var result = Run(projectDirectory, androidSdk, javaSdk,
            ["--init-script", initScript, "--project-cache-dir", Path.Combine(buildDirectory, "project-cache"),
             $"-PbinderyModule={module}", $"-PbinderyBuildDirectory={buildDirectory}", $":{module}:assemble{configuration}"]);
        if (result.ExitCode != 0)
            throw new InvalidDataException($"Gradle could not build {module}:\n{result.Output}{result.Error}");
        Console.Write(result.Output);
        Console.Write(result.Error);

        string aar = Path.Combine(buildDirectory, "outputs", "aar", $"{module}-{configuration.ToLowerInvariant()}.aar");
        if (!File.Exists(aar))
            throw new InvalidDataException($"Gradle finished without producing {aar}.");
        Console.WriteLine($"Bindery: {aar}");
    }
}
