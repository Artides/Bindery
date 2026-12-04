using System.Diagnostics;

namespace Bindery.Engine.Tests;

/// <summary>Runs native/android/BinderyCore/run-tests.sh: the Kotlin codec on the JVM against the golden generated models.</summary>
public class KotlinCodecTests
{
    private static bool HasAndroidSdk =>
        Environment.GetEnvironmentVariable("ANDROID_HOME") is { Length: > 0 } ||
        new[] { "Library/Android/sdk", "Android/Sdk" }.Any(d => Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), d)));

    [Fact]
    public async Task KotlinCodecMatchesTheWireFormat()
    {
        Assert.SkipUnless(!OperatingSystem.IsWindows() && HasAndroidSdk, "Kotlin codec tests need the Android SDK (and run from bash)");
        string script = Path.GetFullPath(Path.Combine(Contracts.GoldenDirectory, "../../../native/android/BinderyCore/run-tests.sh"));
        using var process = Process.Start(new ProcessStartInfo("/bin/bash", [script])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        })!;
        var stdout = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var stderr = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        Assert.True(process.ExitCode == 0, $"{await stdout}\n{await stderr}");
        Assert.Contains("kotlin codec tests passed", await stdout);
    }
}
