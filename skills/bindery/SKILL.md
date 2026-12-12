---
name: bindery
description: Help developers using Bindery 0.3.0 or later create a .NET mobile integration, change C# native service contracts and their Swift or Kotlin handlers, configure vendor SDKs in Bindery.xml, or diagnose AndroidX and MAUI dependency conflicts.
---

# Bindery

Use the `Bindery` NuGet package on a .NET class library that declares the required iOS or Android target frameworks. Build the integration project in Rider or with `dotnet build path/to/Integration.csproj`. MSBuild runs the engine bundled in the NuGet package. The first build creates `Bindery.xml`, the native projects and glue for the requested targets, and initial stubs for declared native services.

## Modify an existing service

1. Follow the app's project reference or look for `Bindery.xml` next to the integration `.csproj`. Read the config for the module name, service ID prefix, platform settings, and SDK dependencies. Confirm the effective mobile TFMs from `TargetFramework` or `TargetFrameworks`, including imported properties.
2. Find the C# interface by name or by its `[NativeService("id")]` attribute. For example, Battery maps `Contracts/BatteryContracts.cs` and `IBatteryService` to `native/apple/Handlers/BatteryService.swift` and `native/android/bridge/src/main/kotlin/handlers/BatteryService.kt`.
3. Edit the C# contract and its callers. Build the integration to update the C# proxy under `obj/`, Swift glue under `native/apple/Generated/`, and Kotlin glue under `native/android/bridge/src/main/kotlin/generated/`. Change the C# contract to update these generated files.
4. Use the generated protocols and native compiler diagnostics to update the Swift and Kotlin handler signatures. Bindery preserves existing handlers, including their bodies, and creates a stub when a handler file is missing. Use `native/apple/User.xcconfig` for project-specific Xcode settings. Manage API compatibility through normal library versioning and `[Obsolete]` where appropriate.
5. Build each affected target with `dotnet build path/to/Integration.csproj -f <tfm>` using the project's actual TFM. When runtime verification is in scope, build and run the consuming app and call the changed method on a compatible device, simulator, or emulator.

## Create an integration

1. Use a class library that declares the mobile TFMs the app needs. Keep a plain .NET TFM if other projects need platform-independent access to the contracts. Use the SDK and mobile workloads required by the project, Xcode for iOS, and a JDK and Android SDK for Android. Check the build diagnostics when a toolchain component is missing.
2. Add a `PackageReference` to `Bindery` using the repository's NuGet versioning conventions. In a repository with Central Package Management, set the version in `Directory.Packages.props`. For Bindery repository samples, use the feed configured in `samples/nuget.config`, which is populated by `samples/PackageConsumer/pack.sh`.
3. Import the `Bindery` namespace and declare a public C# interface marked with `[NativeService("battery")]`, for example with `Task<double> GetLevelAsync();`. Use `Task` or `Task<T>` for one-shot calls and `IAsyncEnumerable<T>` for streams. A synchronous method returns `void` or a plain value and must complete quickly. Its handler runs on the calling thread, subject to `[MainThread]` dispatch. Use a synchronous native API for a synchronous handler.
4. Build the library, implement the scaffolded handlers using the platform APIs, and build again. Keep `Bindery.xml` and the handler source files in version control.
5. Reference the integration from the app and register `AddBindery()` and the generated `Add<Module>()` extension in DI, such as `AddAcmeDevice()` in Battery. To call a service before the container exists, use `BinderyHost.Start()`, the generated `host.Get<Service>()`, then `services.AddBindery(host)`.

## Integrate a vendor SDK

Edit `Bindery.xml` beside the integration `.csproj`. Resolve relative paths from that directory. Bindery uses local vendor files in place. Check platform support, OS versions, and architectures before calling the SDK from a handler.

- Under `<IOS>`, use `<XCFramework Path="vendor/SDK.xcframework" />` for a local binary. For a Swift package, declare `<SwiftPackage Url="…" Version="…">` with a `<Product Name="…" />` for each product. Check the build diagnostics for slices, linkage, and privacy manifests.
- Under `<Android>`, use `<Maven Group="io.noties.markwon" Artifact="core" Version="4.6.2" />` or `<Library Path="vendor/sdk.aar" />`. `Library` also accepts JAR files. Declare dependencies of local binaries explicitly. Use a named `<Repository Name="vendor" Url="…" Authenticated="true" />` and set `Repository="vendor"` on the Maven declaration when needed. Set `vendorUsername` and `vendorPassword` through user Gradle properties.
- Set `Redistribute="false"` when the app supplies a dynamic XCFramework, Maven artifact, AAR, or JAR. Static XCFrameworks are linked into the bridge and must allow redistribution for a pack to succeed.

Build the mobile target to verify dependency resolution and native compilation. When delivering a NuGet package, run `dotnet pack` and build a separate app that restores the resulting package. The repository's Greeter sample demonstrates this workflow.

### AndroidX and MAUI dependency alignment

After NuGet restore, Bindery resolves the Maven graph with Gradle. It checks the integration project's Android target in `obj/project.assets.json` for corresponding NuGet bindings, including transitive references. It reuses the versions already restored and packages missing Maven artifacts. These artifacts supply Java classes for Kotlin and the app. C# binding APIs come from a NuGet binding.

If the app uses the same AndroidX binding or the integration calls its C# APIs, declare the package on the integration project's Android target and align the version with the consuming MAUI app. Use `Directory.Packages.props` if the solution manages versions centrally. A binding restored only by the app can conflict with classes previously packaged by the integration. Repack the integration after aligning its references.

A `<PackageMapping>` inside `<Android>` overrides the automatic mapping for a Maven component. For example, Greeter's resolved binding can be checked with:

```xml
<PackageMapping Maven="androidx.annotation:annotation"
                Use="Xamarin.AndroidX.Annotation/1.11.0" />
```

With a package ID alone, Bindery checks that the package was restored. With `ID/version`, Bindery requires that exact restored version. To fix a version conflict, change the NuGet references or central versions first, then update the mapping if needed. Bindery does not choose a NuGet version or write minimum versions to a `.props` file. Use `maven` to force the Maven artifact or `ignore` when the app supplies it separately.

## Migrate a legacy project

Build with Bindery 0.3.0 or later. When `Bindery.xml` is missing, Bindery imports `bindery.json`, preserves its settings, and translates paths from the old platform-relative layout. Review the XML and commit it. The XML takes precedence after migration.

Move any still-needed NuGet binding references from the old `native/android/Bindery.Dependencies.props` to explicit `PackageReference` items, using central versions where applicable. Then remove the old generated file and its import. Build the integration and its consuming app to verify the migrated dependencies.
