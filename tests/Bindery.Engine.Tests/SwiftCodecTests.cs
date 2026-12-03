using System.Diagnostics;

namespace Bindery.Engine.Tests;

/// <summary>Runs native/apple/BinderyCore/run-tests.sh: the Swift codec against the golden generated models.</summary>
public class SwiftCodecTests
{
    [Fact]
    public async Task SwiftCodecMatchesTheWireFormat()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Swift tests run on macOS only");
        string script = Path.GetFullPath(Path.Combine(Contracts.GoldenDirectory, "../../../native/apple/BinderyCore/run-tests.sh"));
        using var process = Process.Start(new ProcessStartInfo("/bin/bash", [script])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        })!;
        var stdout = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var stderr = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        Assert.True(process.ExitCode == 0, $"{await stdout}\n{await stderr}");
        Assert.Contains("checks passed", await stdout);
    }
}
