---
name: bindery
description: Create and build Bindery integrations for .NET iOS and Android, edit C# service contracts and their Swift or Kotlin handlers, and configure native SDK dependencies in Bindery.xml.
---

# Bindery

Use [Bindery.Native](https://www.nuget.org/packages/Bindery.Native) from NuGet.org in a .NET class library that owns the C# contracts and the native handlers. MSBuild runs the bundled .NET engine to generate the C# proxies, Swift and Kotlin glue, and the native projects. Use the [developer documentation](https://artides.github.io/Bindery/documentation.html) for the full setup and configuration reference.

## Build an integration

1. Check the library's evaluated target frameworks. Use a mobile TFM for each platform the app needs and a plain .NET TFM if shared projects reference its contracts. Install the matching .NET SDK and workloads, Xcode on macOS for iOS, and a JDK and Android SDK for Android. The engine starts the pinned version of Gradle through the JDK.
2. From the integration library directory, run `dotnet add package Bindery.Native` to add a direct `PackageReference`. Follow the solution's versioning conventions, including `Directory.Packages.props` if it uses Central Package Management. For samples in this repository, populate the local feed with `samples/PackageConsumer/pack.sh` when the required package is missing.
3. Declare a public interface marked with `[NativeService("battery")]`. Use `Task` or `Task<T>` for one-shot calls and `IAsyncEnumerable<T>` for streams. A final `CancellationToken` carries cancellation to the handler. Mark UI operations with `[MainThread]`. Methods returning `void` or a plain value run synchronously, so use a native API that can complete on the calling thread or the main thread as declared.
4. Run `dotnet build path/to/Integration.csproj`. For each mobile target, implement the scaffolded Swift handlers in `native/apple/Handlers/` or Kotlin handlers in `native/android/bridge/src/main/kotlin/handlers/`. Bindery generates each native project when its target is built. Existing files for removed targets remain on disk. Keep `Bindery.xml`, the handler sources, and the generated native project files in version control, including the Gradle wrapper JAR and properties. The [Battery sample](../../samples/Battery) shows a complete integration.
5. Reference the library from the app. Register `AddBindery()` and the generated `Add<Module>()` extension, such as `AddAcmeDevice()`. For a service needed before DI is built, start a host with `BinderyHost.Start()`, get the proxy through `host.Get<Service>()`, and pass the host to `AddBindery(host)`. In MAUI, call `UseBinderyLifecycle()` before `Build()` when the integration handles URL or intent events.

## Edit a service

Find the library through the app's project references or locate `Bindery.xml` beside its `.csproj`. Edit the C# contract and build the affected targets to regenerate the proxies and native protocols. Make matching signature changes in the Swift and Kotlin handlers, preserving their implementation. Bindery creates missing handler stubs and preserves existing handler files. Put custom Xcode settings in `native/apple/User.xcconfig`.

Build each affected platform with `dotnet build path/to/Integration.csproj -f <tfm>`. When verifying runtime behavior, run the consuming app and exercise the service on a matching device, simulator, or emulator. For calls from a native handler into the app, declare a `[ManagedService]` contract and register its C# implementation with `AddManagedService<TContract, TImplementation>()`. See the [Greeter contracts](../../samples/Greeter/Contoso.Greeter/Contracts/GreeterContracts.cs).

## Configure native dependencies

Edit `Bindery.xml` beside the integration `.csproj`. Resolve relative paths from the project directory.

- Under `<IOS>`, declare local binaries with `<XCFramework Path="vendor/SDK.xcframework" />`. Declare Swift packages with `<SwiftPackage Url="…" Version="…">` and a `<Product Name="…" />` for each product. Build the target to verify slices, linkage, and privacy manifests.
- Under `<Android>`, declare Maven coordinates with `<Maven Group="…" Artifact="…" Version="…" />` and local AARs or JARs with `<Library Path="vendor/sdk.aar" />`. Declare the dependencies of local binaries explicitly. For a private repository, use a named `<Repository Name="vendor" Url="…" Authenticated="true" />`, reference it with `Repository="vendor"`, and supply `vendorUsername` and `vendorPassword` in user Gradle properties.
- Set `Redistribute="false"` when the app supplies a dynamic XCFramework, Maven artifact, AAR, or JAR. Static XCFrameworks are linked into the bridge and must allow redistribution for packing.

### Align Android bindings with the app

After NuGet restore, Bindery resolves the Maven graph through Gradle and checks the integration's Android target in `obj/project.assets.json` for corresponding NuGet bindings, including transitive references. Gradle makes transitive dependencies available to the Kotlin bridge. Bindery selects directly declared Maven artifacts for redistribution by default. Check which transitives the app needs at runtime and supply them through NuGet or opt in to Maven redistribution.

Use `<PackageMapping Maven="group:artifact" Use="Package.Id" />` in `<Android>` to require a specific restored binding. `Use="Package.Id/version"` requires an exact version, `Use="maven"` selects the Maven artifact, including for a transitive dependency. `Use="ignore"` suppresses a directly declared Maven artifact when the app supplies it. Set NuGet versions through package references or central package management. When upgrading to 0.3.3, opt in to transitives that were previously bundled and are still needed at runtime. Remove redundant `ignore` entries for app-provided transitives.

## Package the library

Run `dotnet pack` and build a separate app that restores the resulting integration package. This verifies that native binaries and dependencies reach consumers through NuGet. See the [package consumer sample](../../samples/PackageConsumer).
