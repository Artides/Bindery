using Bindery.Engine.Build;

namespace Bindery.Engine.Native;

internal static class AppleCore
{
    private const string Name = "BinderyCore";
    private const string MinimumIos = "15.0";

    internal static void Build(string sourceDirectory, string configuration, string destination)
    {
        string[] sources = Directory.GetFiles(sourceDirectory, "*.swift").Order(StringComparer.Ordinal).ToArray();
        string parent = Path.GetDirectoryName(destination)!;
        string work = Directory.CreateDirectory(Path.Combine(parent, $".work-{Guid.NewGuid():N}")).FullName;
        try
        {
            var arguments = new List<string> { "-create-xcframework" };
            foreach (var (sdk, suffix) in new[] { ("iphoneos", ""), ("iphonesimulator", "-simulator") })
            {
                string slice = Path.Combine(work, $"ios-arm64{suffix}");
                string framework = Path.Combine(slice, Name + ".framework");
                string modules = Path.Combine(framework, "Modules", Name + ".swiftmodule");
                Directory.CreateDirectory(modules);
                string triple = "arm64-apple-ios" + suffix;
                string module = Path.Combine(modules, triple + ".swiftmodule");
                string sdkPath = Run("xcrun", ["--sdk", sdk, "--show-sdk-path"]).Trim();
                Run("xcrun",
                    ["--sdk", sdk, "swiftc", configuration == "Debug" ? "-Onone" : "-O", "-g",
                     "-parse-as-library", "-swift-version", "5", "-target", $"arm64-apple-ios{MinimumIos}{suffix}", "-sdk", sdkPath,
                     "-module-name", Name, "-emit-library", "-enable-library-evolution", "-emit-module-path", module,
                     "-emit-module-interface-path", Path.Combine(modules, triple + ".swiftinterface"),
                     "-Xlinker", "-install_name", "-Xlinker", $"@rpath/{Name}.framework/{Name}",
                     "-o", Path.Combine(framework, Name), .. sources]);
                File.Delete(module);
                File.WriteAllText(Path.Combine(framework, "Info.plist"), FrameworkPlist);
                arguments.AddRange(["-framework", framework]);
                string symbols = Path.Combine(framework, Name + ".dSYM");
                if (Directory.Exists(symbols))
                {
                    string relocated = Path.Combine(slice, Name + ".framework.dSYM");
                    Directory.Move(symbols, relocated);
                    arguments.AddRange(["-debug-symbols", relocated]);
                }
            }

            string stagedFramework = Path.Combine(work, Name + ".xcframework");
            arguments.AddRange(["-output", stagedFramework]);
            Run("xcodebuild", arguments);
            if (Directory.Exists(destination)) Directory.Delete(destination, recursive: true);
            Directory.Move(stagedFramework, destination);
            Console.WriteLine($"Bindery: {destination}");
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    private static string Run(string command, IEnumerable<string> arguments)
    {
        var result = Tool.Run(command, arguments);
        if (result.ExitCode != 0)
            throw new InvalidDataException($"{command} failed:\n{result.Output}{result.Error}");
        if (result.Error.Length > 0) Console.Write(result.Error);
        return result.Output;
    }

    private const string FrameworkPlist = $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0"><dict>
        <key>CFBundleExecutable</key><string>{Name}</string>
        <key>CFBundleIdentifier</key><string>dev.bindery.core</string>
        <key>CFBundleName</key><string>{Name}</string>
        <key>CFBundlePackageType</key><string>FMWK</string>
        <key>CFBundleShortVersionString</key><string>1.0</string>
        <key>CFBundleVersion</key><string>1</string>
        <key>MinimumOSVersion</key><string>{MinimumIos}</string>
        </dict></plist>
        """;
}
