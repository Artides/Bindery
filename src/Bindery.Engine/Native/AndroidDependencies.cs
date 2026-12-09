using System.Globalization;
using System.Net.Http;
using System.Security;
using System.Text;
using System.Text.Json;
using Bindery.Engine.Cli;
using Bindery.Engine.Config;
using Bindery.Engine.Generators;

namespace Bindery.Engine.Native;

/// <summary>A Maven component of the transitive closure of the declared dependencies.</summary>
public sealed record MavenComponent(string Group, string Artifact, string Version, string Repository, IReadOnlyList<string> Dependencies)
{
    public string Id => $"{Group}:{Artifact}";
    public override string ToString() => $"{Id}:{Version}";
}

/// <summary>How one component reaches the app (§6.4).</summary>
public abstract record AndroidDependencyDecision(MavenComponent Component)
{
    /// <summary>Provided by a NuGet package (AndroidX, Kotlin, Play Services…): a PackageReference.</summary>
    public sealed record NuGet(MavenComponent Component, string PackageId, string PackageVersion) : AndroidDependencyDecision(Component);

    /// <summary>Embedded in the integration package: an AndroidMavenLibrary, downloaded by the .NET for Android build.</summary>
    public sealed record Maven(MavenComponent Component) : AndroidDependencyDecision(Component);

    /// <summary>Excluded on request (<c>packageMappings</c>: <c>ignore</c>).</summary>
    public sealed record Ignored(MavenComponent Component) : AndroidDependencyDecision(Component);
}

/// <summary>
/// Android dependencies (§6.4): Gradle computes the transitive closure; each component becomes a PackageReference
/// when .NET for Android knows a NuGet package that provides it (the map behind XA4242), otherwise an
/// <c>AndroidMavenLibrary</c> with <c>Bind="false"</c>. Bindery keeps no map of its own: exceptions go to
/// <c>packageMappings</c> in <c>bindery.json</c>. The result is written to <c>native/android/Bindery.Dependencies.props</c>,
/// committed, so the build needs neither Gradle resolution nor the network.
/// </summary>
public static class AndroidDependencies
{
    public const string PropsFile = "Bindery.Dependencies.props";
    private const string MicrosoftPackagesUrl = "https://aka.ms/ms-nuget-packages";

    // ------------------------------------------------------------------ resolution

    /// <summary>Resolves the closure of the declared Maven dependencies with Gradle (network, credentials from gradle.properties).</summary>
    public static IReadOnlyList<MavenComponent> Resolve(BinderyConfig config, string workDir, Action<string>? log = null)
    {
        if (config.Android.Dependencies.Count == 0) return [];
        Directory.CreateDirectory(Path.Combine(workDir, "resolve"));
        var repos = string.Concat(config.Android.Repositories.Select(r => "\n        " + (r.Authenticated
            ? $"maven {{ name = \"{r.Name}\"; url = uri(\"{r.Url}\"); credentials(PasswordCredentials::class) }}"
            : $"maven {{ name = \"{r.Name}\"; url = uri(\"{r.Url}\") }}")));
        File.WriteAllText(Path.Combine(workDir, "settings.gradle.kts"),
            "pluginManagement { repositories { google(); mavenCentral(); gradlePluginPortal() } }\n" +
            $"dependencyResolutionManagement {{\n    repositories {{\n        google()\n        mavenCentral(){repos}\n    }}\n}}\n" +
            "rootProject.name = \"bindery-resolve\"\ninclude(\":resolve\")\n");
        File.WriteAllText(Path.Combine(workDir, "build.gradle.kts"),
            $"plugins {{ id(\"com.android.library\") version \"{GradleProjectGenerator.AndroidGradlePluginVersion}\" apply false }}\n");
        File.WriteAllText(Path.Combine(workDir, "gradle.properties"), "android.useAndroidX=true\norg.gradle.jvmargs=-Xmx2g\n");
        var deps = string.Concat(config.Android.Dependencies.Select(d => $"    implementation(\"{d.Coordinate}\")\n"));
        File.WriteAllText(Path.Combine(workDir, "resolve", "build.gradle.kts"),
            "plugins { id(\"com.android.library\") }\n" +
            $"android {{ namespace = \"bindery.resolve\"; compileSdk = 36; defaultConfig {{ minSdk = {config.Android.MinSdk} }} }}\n" +
            "dependencies {\n" + deps + "}\n" +
            """
            tasks.register("binderyResolve") {
                val result = configurations.getByName("releaseRuntimeClasspath").incoming.resolutionResult
                doLast {
                    result.allComponents.forEach { c ->
                        val id = c.id
                        if (id is org.gradle.api.artifacts.component.ModuleComponentIdentifier) {
                            val deps = c.dependencies.filterIsInstance<org.gradle.api.artifacts.result.ResolvedDependencyResult>()
                                .mapNotNull { (it.selected.id as? org.gradle.api.artifacts.component.ModuleComponentIdentifier)?.let { m -> "${m.group}:${m.module}" } }
                            // Internal API: the repository that served the component (Google, MavenRepo or a declared name).
                            val repo = try { (c as org.gradle.api.internal.artifacts.result.ResolvedComponentResultInternal).repositoryId ?: "" } catch (e: Throwable) { "" }
                            println("BINDERY_DEP ${id.group}|${id.module}|${id.version}|$repo|" + deps.joinToString(","))
                        }
                    }
                }
            }

            """);
        Directory.CreateDirectory(Path.Combine(workDir, "gradle", "wrapper"));
        File.WriteAllBytes(Path.Combine(workDir, "gradle", "wrapper", "gradle-wrapper.jar"), GenerateCommand.ReadEmbeddedResource("gradle/gradle-wrapper.jar"));
        File.WriteAllText(Path.Combine(workDir, "gradle", "wrapper", "gradle-wrapper.properties"),
            $"distributionUrl=https\\://services.gradle.org/distributions/gradle-{GradleProjectGenerator.GradleVersion}-bin.zip\n");
        string gradlew = Path.Combine(workDir, "gradlew");
        File.WriteAllBytes(gradlew, GenerateCommand.ReadEmbeddedResource("gradle/gradlew"));
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(gradlew, (UnixFileMode)0b111_101_101);

        log?.Invoke("bindery: resolving the Maven dependencies with Gradle…");
        var env = new Dictionary<string, string?>();
        if (Environment.GetEnvironmentVariable("ANDROID_HOME") is null && AndroidSdk() is { } sdk) env["ANDROID_HOME"] = sdk;
        var result = Tool.Run(gradlew, ["-q", "--console=plain", ":resolve:binderyResolve"], workDir, env);
        if (result.ExitCode != 0)
            throw new InvalidDataException($"Gradle could not resolve the Android dependencies:\n{result.Error}{result.Output}");
        var components = new List<MavenComponent>();
        foreach (var line in result.Output.Split('\n'))
        {
            if (!line.StartsWith("BINDERY_DEP ", StringComparison.Ordinal)) continue;
            var componentFields = line["BINDERY_DEP ".Length..].Trim().Split('|');
            if (componentFields.Length < 5) continue;
            components.Add(new MavenComponent(componentFields[0], componentFields[1], componentFields[2], componentFields[3], componentFields[4].Split(',', StringSplitOptions.RemoveEmptyEntries)));
        }
        return components;
    }

    private static string? AndroidSdk()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new[] { Path.Combine(home, "Library", "Android", "sdk"), Path.Combine(home, "Android", "Sdk") }.FirstOrDefault(Directory.Exists);
    }

    // ------------------------------------------------------------------ decisions

    /// <summary>The Maven → NuGet map of .NET for Android (behind XA4242): javaId (group:artifact) → NuGet id.</summary>
    public static IReadOnlyDictionary<string, string> MicrosoftPackages(Action<string>? log = null)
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
                log?.Invoke($"bindery: downloading the .NET for Android package map ({MicrosoftPackagesUrl})…");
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

    /// <summary>The cache shared with .NET for Android's AndroidMavenLibrary support.</summary>
    public static string MavenCacheDirectory()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsWindows()) return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "dotnet-android", "MavenCacheDirectory");
        if (OperatingSystem.IsMacOS()) return Path.Combine(home, "Library", "Caches", "dotnet-android", "MavenCacheDirectory");
        return Path.Combine(home, ".cache", "dotnet-android", "MavenCacheDirectory");
    }

    public static IReadOnlyList<AndroidDependencyDecision> Decide(IReadOnlyList<MavenComponent> components, BinderyConfig config,
        IReadOnlyDictionary<string, string> microsoftPackages, Func<string, string, string?> nugetVersion)
    {
        var decisions = new List<AndroidDependencyDecision>();
        foreach (var c in components)
        {
            if (config.Android.PackageMappings.TryGetValue(c.Id, out var mapping))
            {
                if (mapping.Equals("ignore", StringComparison.OrdinalIgnoreCase)) { decisions.Add(new AndroidDependencyDecision.Ignored(c)); continue; }
                if (mapping.Equals("maven", StringComparison.OrdinalIgnoreCase)) { decisions.Add(new AndroidDependencyDecision.Maven(c)); continue; }
                var parts = mapping.Split('/', 2);
                string version = parts.Length == 2 ? parts[1] : nugetVersion(parts[0], c.Version) ?? throw new InvalidDataException($"no version of NuGet package {parts[0]} found for {c}");
                decisions.Add(new AndroidDependencyDecision.NuGet(c, parts[0], version));
                continue;
            }
            if (microsoftPackages.TryGetValue(c.Id, out var packageId))
            {
                string version = nugetVersion(packageId, c.Version)
                    ?? throw new InvalidDataException($"{c} maps to NuGet package {packageId}, but no version of it was found");
                decisions.Add(new AndroidDependencyDecision.NuGet(c, packageId, version));
            }
            else decisions.Add(new AndroidDependencyDecision.Maven(c));
        }
        return decisions;
    }

    /// <summary>
    /// The NuGet version for a Java version: the highest stable version with the same major version, else the
    /// highest stable one. A Maven dependency means "this version or later", and old revisions of the AndroidX
    /// packages target the retired MonoAndroid framework (NU1703), so the newest compatible one is the safe choice.
    /// </summary>
    public static string? PickVersion(IEnumerable<string> available, string javaVersion)
    {
        var stable = available.Where(v => !v.Contains('-')).Select(v => (Text: v, Parts: Numbers(v))).Where(v => v.Parts.Length > 0).ToList();
        if (stable.Count == 0) return null;
        var java = Numbers(javaVersion);
        var sameMajor = java.Length == 0 ? [] : stable.Where(v => v.Parts[0] == java[0]).ToList();
        var candidates = sameMajor.Count > 0 ? sameMajor : stable;
        return candidates.MaxBy(v => v.Parts, PartsComparer.Instance).Text;
    }

    private static int[] Numbers(string v)
    {
        var parts = new List<int>();
        foreach (var s in v.Split('.'))
        {
            if (!int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out int n)) break;
            parts.Add(n);
        }
        return [.. parts];
    }

    private sealed class PartsComparer : IComparer<int[]>
    {
        public static readonly PartsComparer Instance = new();
        public int Compare(int[]? a, int[]? b)
        {
            a ??= []; b ??= [];
            for (int i = 0; i < Math.Max(a.Length, b.Length); i++)
            {
                int c = (i < a.Length ? a[i] : 0).CompareTo(i < b.Length ? b[i] : 0);
                if (c != 0) return c;
            }
            return 0;
        }
    }

    /// <summary>Versions of a package on nuget.org (public metadata).</summary>
    public static Func<string, string, string?> NuGetOrgVersions(Action<string>? log = null)
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        var cache = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        return (id, javaVersion) =>
        {
            if (!cache.TryGetValue(id, out var versions))
            {
                log?.Invoke($"bindery: looking up {id} on nuget.org");
                string json = http.GetStringAsync($"https://api.nuget.org/v3-flatcontainer/{id.ToLowerInvariant()}/index.json").GetAwaiter().GetResult();
                using var doc = JsonDocument.Parse(json);
                cache[id] = versions = [.. doc.RootElement.GetProperty("versions").EnumerateArray().Select(v => v.GetString()!)];
            }
            return PickVersion(versions, javaVersion);
        };
    }

    // ------------------------------------------------------------------ MSBuild items

    /// <summary>
    /// <c>Bindery.Dependencies.props</c>: imported by the integration project for the Android target. Every item carries
    /// <c>Visible</c>: the workload's <c>_BuildAndroidGradleProjects</c> batches on that metadata of all AndroidLibrary
    /// items (MSB4096 otherwise).
    /// </summary>
    /// <remarks>PackageReferences must exist at restore, hence a committed file rather than items added by a target.</remarks>
    public static string Props(BinderyConfig config, IReadOnlyList<AndroidDependencyDecision> decisions)
    {
        var sb = new StringBuilder();
        sb.Append("<Project>\n");
        sb.Append("  <!--\n    Written by 'bindery add android' from bindery.json (§6.4). Do not edit: change bindery.json and run\n");
        sb.Append("    'bindery add android' again. NuGet packages provide what .NET for Android maps (XA4242); the rest\n");
        sb.Append("    travels in this package as AndroidMavenLibrary or AndroidLibrary, without bindings.\n  -->\n");
        sb.Append("  <ItemGroup Condition=\"$([MSBuild]::GetTargetPlatformIdentifier('$(TargetFramework)')) == 'android'\">\n");
        foreach (var d in decisions.OfType<AndroidDependencyDecision.NuGet>().GroupBy(d => d.PackageId, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var top = d.MaxBy(x => Numbers(x.PackageVersion), PartsComparer.Instance)!;
            sb.Append($"    <!-- {Escape(string.Join(", ", d.Select(x => x.Component.ToString()).Distinct())).Replace("--", "- -")} -->\n");
            sb.Append($"    <PackageReference Include=\"{Escape(top.PackageId)}\" Version=\"{Escape(top.PackageVersion)}\" />\n");
        }
        foreach (var d in decisions.OfType<AndroidDependencyDecision.Maven>().OrderBy(d => d.Component.Id, StringComparer.Ordinal))
        {
            string repo = d.Component.Repository switch
            {
                "Google" => " Repository=\"Google\"",
                "MavenRepo" or "" => "",
                var name => config.Android.Repositories.FirstOrDefault(r => r.Name == name) is { } r ? $" Repository=\"{Escape(r.Url)}\"" : "",
            };
            sb.Append($"    <AndroidMavenLibrary Include=\"{Escape(d.Component.Id)}\" Version=\"{Escape(d.Component.Version)}\"{repo} Bind=\"false\" Pack=\"true\" Visible=\"false\" />\n");
        }
        foreach (var d in decisions.OfType<AndroidDependencyDecision.Ignored>())
            sb.Append($"    <AndroidIgnoredJavaDependency Include=\"{Escape(d.Component.ToString())}\" />\n");
        foreach (var lib in config.Android.Libraries)
            sb.Append($"    <AndroidLibrary Include=\"$(MSBuildThisFileDirectory){Escape(lib.Path)}\" Bind=\"false\" Pack=\"{(lib.Redistribute ? "true" : "false")}\" Visible=\"false\" />\n");
        sb.Append("  </ItemGroup>\n</Project>\n");
        return sb.ToString();
    }

    private static string Escape(string s) => SecurityElement.Escape(s);
}
