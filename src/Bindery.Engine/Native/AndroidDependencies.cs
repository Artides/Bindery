using System.Text.Json;
using Bindery.Engine.Build;
using Bindery.Engine.Config;
using Bindery.Engine.Generators;
using Bindery.Engine.Util;

namespace Bindery.Engine.Native;

internal sealed record MavenArtifact(string Id, string Version, string Path);

internal static class AndroidDependencies
{
    private const string MicrosoftPackagesUrl = "https://aka.ms/ms-nuget-packages";

    internal static void Prepare(GenerateOptions options)
    {
        var config = BinderyConfig.Load(options.ProjectDir);
        string output = options.CSharpOut!;
        var libraries = config.Android.Libraries.Select(l =>
            (Path: Path.GetFullPath(l.Path, options.ProjectDir), Pack: l.Redistribute)).ToList();
        if (config.Android.Dependencies.Count > 0)
        {
            var artifacts = Resolve(config, Path.Combine(output, "maven"), options);
            var restored = RestoredPackages(options.AssetsFile!, options.Framework!);
            var map = MicrosoftPackages();
            foreach (var artifact in artifacts)
            {
                if (IsProvided(artifact, config, restored, map)) continue;
                bool pack = config.Android.Dependencies.All(d => $"{d.Group}:{d.Artifact}" != artifact.Id || d.Redistribute);
                libraries.Add((artifact.Path, pack));
            }
        }

        foreach (var library in libraries)
            if (!File.Exists(library.Path)) throw new InvalidDataException($"Android library not found: {library.Path}");
        var writer = new OutputWriter();
        writer.Write(Path.Combine(output, "android-pack.txt"), string.Join('\n', libraries.Where(l => l.Pack).Select(l => l.Path).Distinct()));
        writer.Write(Path.Combine(output, "android-external.txt"), string.Join('\n', libraries.Where(l => !l.Pack).Select(l => l.Path).Distinct()));
    }

    internal static bool IsProvided(MavenArtifact artifact, BinderyConfig config, IReadOnlyDictionary<string, string> restored,
        IReadOnlyDictionary<string, string> map)
    {
        if (config.Android.PackageMappings.TryGetValue(artifact.Id, out string? mapping))
        {
            if (mapping.Equals("ignore", StringComparison.OrdinalIgnoreCase)) return true;
            if (mapping.Equals("maven", StringComparison.OrdinalIgnoreCase)) return false;
            var parts = mapping.Split('/', 2);
            if (!restored.TryGetValue(parts[0], out var version) ||
                (parts.Length == 2 && !string.Equals(parts[1], version, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException($"{artifact.Id} requires NuGet {mapping}. Add that PackageReference for Android and build again.");
            return true;
        }
        // Kotlin's jdk7/jdk8 Maven shims are folded into stdlib by current Kotlin tooling.
        return map.TryGetValue(artifact.Id, out var packageId) && restored.ContainsKey(packageId);
    }

    internal static Dictionary<string, string> RestoredPackages(string assetsFile, string framework)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(assetsFile));
        var targets = document.RootElement.GetProperty("targets");
        if (!targets.TryGetProperty(framework, out var target))
            throw new InvalidDataException($"No restored NuGet target '{framework}' in {assetsFile}.");
        return target.EnumerateObject().Where(p => p.Value.GetProperty("type").GetString() == "package")
            .Select(p => p.Name.Split('/', 2)).ToDictionary(p => p[0], p => p[1], StringComparer.OrdinalIgnoreCase);
    }

    private static IReadOnlyList<MavenArtifact> Resolve(BinderyConfig config, string workDir, GenerateOptions options)
    {
        var output = new OutputWriter();
        output.Write(Path.Combine(workDir, "settings.gradle.kts"),
            GradleProjectGenerator.ProjectSettings("bindery-resolve", "resolve",
                config.Android.Repositories.Select(r => (r.Name, r.Url, r.Authenticated)).ToList(),
                config.Android.Dependencies.Where(d => d.Repository is not null).Select(d => (d.Group, d.Artifact, d.Repository!)).ToList()));
        output.Write(Path.Combine(workDir, "gradle.properties"), "android.useAndroidX=true\norg.gradle.jvmargs=-Xmx2g\n");
        var deps = string.Concat(config.Android.Dependencies.Select(d => $"    implementation({GradleProjectGenerator.Quote(d.Coordinate)})\n"));
        output.Write(Path.Combine(workDir, "resolve", "build.gradle.kts"),
            $"plugins {{ id(\"com.android.library\") version \"{GradleProjectGenerator.AndroidGradlePluginVersion}\" }}\n" +
            $"android {{ namespace = \"bindery.resolve\"; compileSdk = 36; defaultConfig {{ minSdk = {config.Android.MinSdk} }} }}\n" +
            "dependencies {\n" + deps + "}\n" +
            """
            tasks.register("binderyResolve") {
                val artifacts = configurations.getByName("releaseRuntimeClasspath").incoming.artifacts
                doLast {
                    artifacts.artifacts.forEach { artifact ->
                        val id = artifact.id.componentIdentifier
                        if (id is org.gradle.api.artifacts.component.ModuleComponentIdentifier) {
                            println("BINDERY_ARTIFACT ${id.group}:${id.module}|${id.version}|${artifact.file.absolutePath}")
                        }
                    }
                }
            }

            """);
        string wrapper = Path.Combine(workDir, "gradle", "wrapper", "gradle-wrapper.jar");
        output.WriteBytes(wrapper, GenerateCommand.ReadEmbeddedResource("gradle/gradle-wrapper.jar"));
        output.Write(Path.ChangeExtension(wrapper, ".properties"), GradleProjectGenerator.WrapperProperties());

        Console.WriteLine("Bindery: resolving Android SDK dependencies with Gradle.");
        var environment = new Dictionary<string, string?>
        {
            ["ANDROID_HOME"] = options.AndroidSdk,
            ["ANDROID_SDK_ROOT"] = options.AndroidSdk,
            ["JAVA_HOME"] = options.JavaSdk,
        };
        var result = Tool.Run(Path.Combine(options.JavaSdk!, "bin", "java"),
            ["-classpath", wrapper, "org.gradle.wrapper.GradleWrapperMain", "-q", "--console=plain", ":resolve:binderyResolve"],
            workDir, environment);
        if (result.ExitCode != 0)
            throw new InvalidDataException($"Gradle could not resolve the Android dependencies:\n{result.Error}{result.Output}");
        return result.Output.Split('\n').Where(line => line.StartsWith("BINDERY_ARTIFACT ", StringComparison.Ordinal))
            .Select(line => line["BINDERY_ARTIFACT ".Length..].TrimEnd('\r').Split('|', 3))
            .Where(fields => Path.GetExtension(fields[2]) is ".jar" or ".aar")
            .Select(fields => new MavenArtifact(fields[0], fields[1], fields[2])).ToList();
    }

    /// <summary>The Maven → NuGet map of .NET for Android (behind XA4242): javaId (group:artifact) → NuGet id.</summary>
    private static IReadOnlyDictionary<string, string> MicrosoftPackages()
    {
        string cache = MavenCacheDirectory();
        var file = Directory.Exists(cache)
            ? new DirectoryInfo(cache).GetFiles("microsoft-packages-*.json").OrderByDescending(f => f.Name, StringComparer.Ordinal).FirstOrDefault()
            : null;
        string json;
        if (file is not null && file.LastWriteTimeUtc > DateTime.UtcNow.AddDays(-7)) json = File.ReadAllText(file.FullName);
        else
        {
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
                json = http.GetStringAsync(MicrosoftPackagesUrl).GetAwaiter().GetResult();
                Directory.CreateDirectory(cache);
                File.WriteAllText(Path.Combine(cache, $"microsoft-packages-{DateTime.UtcNow:yyyyMMdd}.json"), json);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
            {
                if (file is null) throw new InvalidDataException($"the .NET for Android package map is not available offline: {ex.Message}");
                json = File.ReadAllText(file.FullName);
            }
        }
        using var doc = JsonDocument.Parse(json);
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in doc.RootElement.GetProperty("packages").EnumerateArray())
            if (p.TryGetProperty("javaId", out var j) && p.TryGetProperty("nugetId", out var n) && j.GetString() is { } jid && n.GetString() is { } nid)
                map[jid] = nid;
        return map;
    }

    private static string MavenCacheDirectory()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsWindows())
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "dotnet-android", "MavenCacheDirectory");
        return OperatingSystem.IsMacOS()
            ? Path.Combine(home, "Library", "Caches", "dotnet-android", "MavenCacheDirectory")
            : Path.Combine(home, ".cache", "dotnet-android", "MavenCacheDirectory");
    }
}
