<div align="center">
  <img src="docs/assets/img/mark.svg" width="72" height="72" alt="">
  <h1>Bindery</h1>
  <p><strong>Native APIs. One C# contract.</strong></p>
  <p>
    <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-247254" alt="MIT license"></a>
    <a href="global.json"><img src="https://img.shields.io/badge/.NET-10-512bd4" alt=".NET 10"></a>
    <a href="samples/Battery"><img src="https://img.shields.io/badge/platforms-iOS%20%2B%20Android-314c46" alt="iOS and Android"></a>
    <a href="https://www.nuget.org/packages/Bindery.Native"><img src="https://img.shields.io/nuget/v/Bindery.Native" alt="Bindery.Native version on NuGet"></a>
  </p>
  <p>
    <a href="https://artides.github.io/Bindery/">Website</a> ·
    <a href="https://artides.github.io/Bindery/documentation.html">Documentation</a> ·
    <a href="https://www.nuget.org/packages/Bindery.Native">NuGet</a> ·
    <a href="samples">Samples</a> ·
    <a href="skills/bindery/SKILL.md">AI Skill</a>
  </p>
</div>

Need a Swift or Kotlin SDK in your .NET app and can't find suitable bindings? Define the operations you need in a C# interface and implement them in Swift and Kotlin using the SDK's native APIs.

Bindery runs through MSBuild to generate typed C# proxies, native bridges, and Xcode and Gradle projects. Your app calls the interface. Your handlers implement the platform behavior.

```csharp
using Bindery;

[NativeService("battery")]
public interface IBatteryService
{
    Task<BatteryState> GetStateAsync(CancellationToken cancellationToken = default);
}

public enum ChargeStatus { Unknown, Charging, Discharging, Full }

public sealed record BatteryState(double Level, ChargeStatus Status, DateTime ReadAt);
```

This is the one-shot read from the [Battery contract](samples/Battery/Acme.Device/Contracts/BatteryContracts.cs).

| Define | Build | Implement | Call |
| --- | --- | --- | --- |
| Write the C# contract | MSBuild runs Bindery and generates the proxies, bridges, and native projects | Fill in the Swift and Kotlin handlers | Inject the interface and call it from .NET |

Bindery generates and links the native project for each mobile target as it is built. Existing native files for platforms outside the integration project’s target frameworks remain on disk and are hidden from the project view.

## Quick start

From the repository root, build the local NuGet feed and try Battery on either mobile target. The feed script builds both platforms, so set up both toolchains before running it.

```sh
./samples/PackageConsumer/pack.sh
dotnet build samples/Battery/Acme.Device.MauiApp -f net10.0-ios
# Or build for Android:
dotnet build samples/Battery/Acme.Device.MauiApp -f net10.0-android
```

For your own integration, install [Bindery.Native](https://www.nuget.org/packages/Bindery.Native) from NuGet directly in the integration library. Follow the [Battery walkthrough](https://artides.github.io/Bindery/documentation.html#first-integration) and [installation guide](https://artides.github.io/Bindery/documentation.html#install).

## What you can build

- Expose synchronous calls, async methods, and cancellable streams through typed C# contracts.
- Call back into .NET from Swift or Kotlin with a managed service.
- Declare Swift packages, XCFrameworks, Maven artifacts, and local AAR or JAR files in `Bindery.xml`.
- Regenerate the bridge while preserving existing handlers, then ship a reusable integration as a NuGet package.

**Requirements.** Use the [.NET SDK pinned by this repository](global.json) and the iOS or Android workload for your target. MAUI apps also need the MAUI workload. iOS builds use macOS and Xcode 27.2 with arm64 devices or Apple silicon simulators. Android builds use JDK 17+ and the Android SDK, including API 36 for Gradle. Battery targets iOS 15+ and Android API 28+.

For apps using `ServiceCollection` directly, import `Microsoft.Extensions.DependencyInjection` where you call `AddBindery()` and `BuildServiceProvider()`. `Bindery.Native` supplies the dependency through NuGet.

## Android Maven dependencies

Starting with 0.3.3, Gradle resolves the full Maven graph for Kotlin compilation. Bindery redistributes Maven artifacts selected by a direct `<Maven>` declaration or by `<PackageMapping Maven="group:artifact" Use="maven" />`, subject to binding overrides and `Redistribute`. The app or its NuGet bindings supply any other transitive artifacts required at runtime.

When upgrading, opt in to transitives that your integration previously bundled and that the app still needs. You can remove `Use="ignore"` entries for transitives supplied by the app. See [Android package mappings](docs/documentation.html#android-mapping).

## AI coding agents

Point a compatible agent at [`skills/bindery/SKILL.md`](skills/bindery/SKILL.md). The skill shows it how to define contracts, implement handlers, configure native dependencies, and build the integration through MSBuild.

## Working examples

- [Battery](samples/Battery) reads charge state, streams updates, and displays a native dialog from a MAUI app.
- [Greeter](samples/Greeter) exercises native SDK dependencies, native-to-managed calls, and native views.
- [Package Consumer](samples/PackageConsumer) uses the packed Greeter integration in a separate app.

See the [technical documentation](https://artides.github.io/Bindery/documentation.html), [repository architecture](CLAUDE.md), and [milestone notes](docs/piano.md) for more detail.
