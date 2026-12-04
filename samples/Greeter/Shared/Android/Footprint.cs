namespace Contoso.Greeter.Samples;

/// <summary>The resident set size of the process (VmRSS): .NET and Kotlin together.</summary>
internal static class Footprint
{
    public static long Bytes()
    {
        foreach (var line in File.ReadLines("/proc/self/status"))
            if (line.StartsWith("VmRSS:", StringComparison.Ordinal))
                return long.Parse(line[6..].Trim().Split(' ')[0]) * 1024;
        throw new InvalidOperationException("VmRSS not found in /proc/self/status");
    }
}
