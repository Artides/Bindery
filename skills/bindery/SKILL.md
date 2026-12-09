---
name: bindery
description: Help developers using Bindery in a .NET consumer project change an existing native service and its Swift or Kotlin handlers, scaffold a mobile integration, or add an iOS or Android vendor SDK.
---

# Bindery

Use the CLI version that matches the project's `Bindery` NuGet package. Run project commands from the integration directory containing a single `.csproj`, or select the integration with `--project path/to/Integration.csproj`. See `bindery --help` for the full syntax.

## Modify an existing service

1. Follow the app's project reference or search for `bindery.json` next to the integration `.csproj`. Read the config for the module name, service ID prefix, platform settings, and SDK dependencies. Confirm enabled targets from the project's `TargetFramework` or `TargetFrameworks` (including imported properties). The mobile TFMs determine which platform bindings to generate.
2. Find the C# interface by name or by its `[NativeService("id")]` attribute. Search for the corresponding generated protocol and the class that implements it. Battery maps `Contracts/BatteryContracts.cs` and `IBatteryService` to `native/apple/Handlers/BatteryService.swift` and `native/android/bridge/src/main/kotlin/handlers/BatteryService.kt`.
3. Edit the C# contract and any affected callers. When compatibility with a committed revision matters, run `bindery sync` after the edit to compare against `HEAD`, or use `--base <revision>` for a release tag or branch. It reports compatible and breaking changes and lists affected handlers for the selected target. Pass `--platform ios` or `--platform android` to review each platform. Use `--fail-on-breaking` when a breaking change should fail the check.
4. Run `bindery generate --platform ios` and/or `bindery generate --platform android` for the configured mobile targets. Use `--framework <tfm>` for explicit selection, including TFMs with a platform version suffix. Generation updates the C# proxy under `obj/`, Swift glue under `native/apple/Generated/`, Kotlin glue under `native/android/bridge/src/main/kotlin/generated/`, and generated Xcode and Gradle project files. Make binding changes in the contract and regenerate.
5. Update the Swift and Kotlin handlers to match the generated protocols, including new methods and changed signatures. Bindery scaffolds a handler file when it is missing. Existing handler files contain developer-maintained code and are preserved as-is, so regeneration leaves any new methods for you to implement. Use `native/apple/User.xcconfig` for project-specific Xcode settings.
6. Build each affected mobile target with `dotnet build -f <tfm>` from the integration directory. A normal build regenerates bindings and compiles the native library. When runtime verification is in scope, build and run the consuming app on a compatible device, simulator, or emulator and call the changed method through the C# service. Report generation, native compilation, and runtime results separately.

## Create an integration

1. Choose an existing or new .NET class library for the integration. Select iOS, Android, or both based on the app's targets. Check the toolchain with `bindery doctor` or `bindery doctor --platform ios` / `--platform android` for a single platform.
2. Run `bindery init` for both platforms, or pass `--platform ios` or `--platform android`. Apply its printed project changes, including the `Bindery` package reference and mobile TFMs. Set the supported OS versions in the project consistently with `bindery.json`. Keep the plain .NET TFM if other projects need platform-independent access to the contracts.
3. Follow Battery's pattern. Import the `Bindery` namespace, mark a public interface with `[NativeService("battery")]`, and declare a method such as `Task<double> GetLevelAsync();`. Use `Task` or `Task<T>` for one-shot calls and `IAsyncEnumerable<T>` for streams. Return `void` or a plain value for a synchronous method: its handler is a plain `throws` function in Swift and a plain `fun` in Kotlin, runs on the calling thread, and must be quick. `[MainThread]` works on both kinds. Never emulate a synchronous call by blocking on a `Task`. To call a service before the dependency injection container exists, use `BinderyHost.Start()`, the generated `host.Get<Service>()`, then `services.AddBindery(host)`. Generate for each mobile target, implement the scaffolded handlers using the platform APIs, and build each target as above.
4. For a runtime check, reference the integration from the app and register `AddBindery()` and the generated `Add<Module>()` extension in DI (`AddAcmeDevice()` in Battery). Resolve the interface and invoke the method on each tested platform.

## Integrate a vendor SDK

Start from an initialized integration and identify the vendor artifact, supported platforms, OS versions, and architectures. Greeter demonstrates XCFrameworks and Swift packages on iOS, and Maven artifacts, AARs, and JARs on Android.

- For iOS, run `bindery add ios --xcframework ../vendor/SDK.xcframework` for a local binary. It is copied into `native/apple/Frameworks/`. For a Swift package, use `bindery add ios --spm <url> --version <minimum-version> --product <name>`. Check the registration in `bindery.json` and verify the XCFramework has the slices needed for the planned device or simulator builds.
- For Android, use `bindery add android --maven group:artifact:version`, `bindery add android --aar ../vendor/sdk.aar`, or `bindery add android --jar ../vendor/sdk.jar`. Local files are copied to `native/android/libs/`. For a private Maven repository, configure it under `android.repositories` and select it with `--repository <name>`. Check `bindery.json` and the generated `native/android/Bindery.Dependencies.props`. Ensure the integration `.csproj` contains `<Import Project="native/android/Bindery.Dependencies.props" />` directly inside `<Project>` so restore sees the dependencies.

Regenerate the affected bindings and native project, call the SDK from the handler, and build the mobile target to verify dependency resolution and native compilation. When runtime verification is in scope, run the app on a supported target and exercise the SDK-backed call.
