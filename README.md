# Bindery

**Write the contract in C#. Implement it in Swift and Kotlin. Call it from your .NET app.**

Bindery turns a C# interface into a typed .NET client and the native code that dispatches calls to your handlers. It generates the Xcode and Gradle projects, builds them through MSBuild, and packages the native libraries with your .NET integration.

This guide builds `Acme.Device`, a library that exposes battery status to an iOS or Android app. The complete implementation is in the [Battery sample](samples/Battery).

## 1. Install the CLI and check your environment

- Install the .NET SDK pinned in [global.json](global.json). For both platforms, run `dotnet workload install ios android`. Install the `maui` workload too if you are building a MAUI app.
- For iOS, use macOS with Xcode 27.2 selected. The native build targets arm64 on devices and Apple silicon simulators. The sample targets iOS 15 and later.
- For Android, install JDK 17 or later and the Android SDK, including API 36 for the native Gradle projects. Set `ANDROID_HOME` to your SDK directory. The sample runs on Android API 28 and later.

Use the same version of the `dotnet-bindery` tool and the `Bindery` NuGet package. The commands below use the local packages built from this checkout. Run this block from the Bindery repository root.

```sh
./samples/PackageConsumer/pack.sh
BINDERY_FEED="$PWD/artifacts/packages"

dotnet tool install --global dotnet-bindery --version 0.2.0 \
  --source "$BINDERY_FEED"
export PATH="$PATH:$HOME/.dotnet/tools"

bindery --version
bindery doctor
```

The version above matches [Directory.Build.props](Directory.Build.props). If you already have the tool installed, use `dotnet tool update` with the same arguments. For an Android-only environment, run `bindery doctor --platform android`. For an iOS-only environment, use `--platform ios`.

## 2. Create an integration library with `bindery init`

From the directory where you want to create your library, run the following in the same shell so `BINDERY_FEED` is available. The NuGet configuration applies to projects in this directory and its subdirectories. If you already have a NuGet configuration here, add the local feed to it and skip `dotnet new nugetconfig`.

```sh
dotnet new nugetconfig
dotnet nuget add source "$BINDERY_FEED" --name bindery-local --configfile nuget.config

dotnet new classlib -n Acme.Device -f net11.0
cd Acme.Device
bindery init
```

`init` creates `bindery.json` and the starting files under `native/`. It prints the changes to make in your project file. Apply them to `Acme.Device.csproj` and set the minimum OS versions.

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFrameworks>net11.0;net11.0-ios;net11.0-android</TargetFrameworks>
    <SupportedOSPlatformVersion Condition="$([MSBuild]::GetTargetPlatformIdentifier('$(TargetFramework)')) == 'ios'">15.0</SupportedOSPlatformVersion>
    <SupportedOSPlatformVersion Condition="$([MSBuild]::GetTargetPlatformIdentifier('$(TargetFramework)')) == 'android'">28</SupportedOSPlatformVersion>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Bindery" Version="0.2.0" />
  </ItemGroup>
</Project>
```

Keep `net11.0` for platform-independent references to your contracts. The mobile targets supply the native transport. For a single-platform library, pass `--platform ios` or `--platform android` to `init` and use the frameworks it prints.

The module name defaults to `AcmeDevice` and the service ID prefix to `acme.device`, both derived from the package ID. Set them at creation with `--name` and `--prefix` when you need explicit names. Use `--force` to rewrite an existing `bindery.json`.

## 3. Write the C# contract

Create `Contracts/BatteryContracts.cs` with this interface and its data types.

```csharp
using Bindery;

namespace Acme.Device;

[NativeService("battery")]
public interface IBatteryService
{
    Task<BatteryState> GetStateAsync(CancellationToken cancellationToken = default);

    IAsyncEnumerable<BatteryState> WatchAsync(
        int intervalMs, CancellationToken cancellationToken);

    [MainThread]
    Task<bool> ConfirmAsync(string title, string message);
}

public enum ChargeStatus { Unknown, Charging, Discharging, Full }

public sealed record BatteryState(double Level, ChargeStatus Status, DateTime ReadAt);
```

Use `Task` or `Task<T>` for one-shot calls and `IAsyncEnumerable<T>` for streams. A final `CancellationToken` lets the caller cancel work on the native side. Mark UI methods with `[MainThread]` to run their native handlers on the platform's main thread.

A method that returns `void` or a plain value is synchronous. Its native handler is an ordinary Swift or Kotlin function that runs on the calling thread and has finished when the call returns, so it suits vendor SDK calls that are themselves synchronous and quick, such as initialization or tracking.

```csharp
[MainThread]
void Start(SdkOptions options);   // inline on the main thread; from another thread the caller waits for it

void Track(string name);          // on the calling thread
```

A synchronous handler blocks its caller, so keep long work in `Task` methods. A synchronous `[MainThread]` call made from a background thread waits for the main thread: do not make it while the main thread is waiting for that thread.

## 4. Add native SDK dependencies with `bindery add`

The battery example uses platform APIs directly, so you can continue to generation. When your own handlers need a vendor SDK, run the appropriate commands from your integration project. Replace the illustrative local file paths with paths to your SDK files.

```sh
# iOS
bindery add ios --xcframework ../vendor/Analytics.xcframework
bindery add ios --spm https://github.com/apple/swift-numerics \
  --version 1.1.1 --product RealModule

# Android
bindery add android --maven io.noties.markwon:core:4.6.2
bindery add android --aar ../vendor/analytics.aar --jar ../vendor/crypto.jar
```

- **iOS.** Bindery copies local XCFrameworks into `native/apple/Frameworks/` and records Swift package URLs, minimum versions, and products in `bindery.json`.
- **Android.** Bindery copies local AARs and JARs into `native/android/libs/`. For Maven dependencies, it resolves the transitive dependency graph and writes the result to `native/android/Bindery.Dependencies.props`. Dependencies with matching .NET packages become NuGet references. Other Maven artifacts become `AndroidMavenLibrary` items.

After the first successful `bindery add android`, add this directly inside the integration library's `<Project>` element. Commit the generated file so restore can see the same dependencies on other machines.

```xml
<Import Project="native/android/Bindery.Dependencies.props" />
```

Use `--dry-run` to preview changes. For a private Maven feed, configure a named entry in `android.repositories` in `bindery.json` and pass `--repository <name>`. Use `android.packageMappings` to override how a Maven component maps to a NuGet package, stays a Maven artifact (`maven`), or is skipped (`ignore`). Use `--no-redistribute` for an XCFramework, Maven artifact, AAR, or JAR that should be used at build time without being included in your package. In a solution that uses Central Package Management the generated references carry no version: `Directory.Packages.props` decides, and the generated versions apply only to packages it does not list.

The [Greeter integration](samples/Greeter/Contoso.Greeter) shows both platforms' dependency configuration and the generated Android import.

## 5. Generate and implement the native handlers

Run `generate` once for each mobile target you configured.

```sh
bindery generate --platform ios
bindery generate --platform android
```

This generates bindings without compiling the native libraries. Use `--framework net11.0-ios` or `--framework net11.0-android` to select the target framework explicitly. Run `dotnet restore` before using `generate --dry-run`.

| Path | What you do there |
| --- | --- |
| `native/apple/Handlers/BatteryService.swift` | Implement the Swift handler. |
| `native/android/bridge/src/main/kotlin/handlers/BatteryService.kt` | Implement the Kotlin handler. |
| `native/apple/AcmeDevice.xcodeproj` and the Gradle project under `native/android/` | Open these in Xcode or Android Studio if you want native editing and navigation. Commit the generated project files. |
| `obj/` and the native `Generated/` or `generated/` directories | Find the generated C# proxy and native glue. Change the C# contract to regenerate them. |

Bindery creates each handler stub once and preserves your edits when you regenerate. For this walkthrough, use the bodies from the [Swift battery handler](samples/Battery/Acme.Device/native/apple/Handlers/BatteryService.swift) and [Kotlin battery handler](samples/Battery/Acme.Device/native/android/bridge/src/main/kotlin/handlers/BatteryService.kt). They read battery state, produce a cancellable stream, and show a native confirmation dialog via `BinderyContext`.

```sh
dotnet build
```

A normal build also runs the generator. It compiles the iOS and Android handlers into the native libraries used by your integration. Commit `bindery.json` and the native files, including the generated Xcode project. The scaffold's `native/.gitignore` covers intermediate generated code and build outputs.

## 6. Call the integration from your .NET app

From the workspace directory, add a reference from your existing app to the integration. Replace `MyApp/MyApp.csproj` with the path to your app.

```sh
dotnet add MyApp/MyApp.csproj reference Acme.Device/Acme.Device.csproj
```

Register Bindery and the generated module in the app's dependency injection container. In MAUI, put this in `MauiProgram` before `builder.Build()`.

```csharp
using Acme.Device;
using Bindery;
using Microsoft.Extensions.DependencyInjection;

// Inside CreateMauiApp
builder.UseMauiApp<App>().UseBinderyLifecycle();
builder.Services.AddBindery().AddAcmeDevice();
```

To call a native service before the container exists, for example to start a vendor SDK at launch, start the bridge yourself and hand it to the container afterwards. Each module generates a `Get…` extension per service.

```csharp
var host = BinderyHost.Start();
host.GetBatteryService();                    // usable now
builder.Services.AddBindery(host).AddAcmeDevice();
```

Only one bridge can run in a process. The container that receives the host owns it and stops it when disposed.

Inject `IBatteryService` into a page or view model and call `await battery.GetStateAsync()`. To watch updates, iterate over `battery.WatchAsync(2000, cancellationToken)` with `await foreach`. Cancel the token when the view goes away.

`UseBinderyLifecycle()` forwards URL and intent events to Bindery. In an app built directly with .NET for iOS or Android, use the same service registration and forward the relevant callbacks to `BinderyLifecycle`. See the [MAUI registration](samples/Battery/Acme.Device.MauiApp/MauiProgram.cs), [battery page](samples/Battery/Acme.Device.MauiApp/BatteryPage.cs), [iOS host](samples/Greeter/Contoso.Greeter.App/AppDelegate.cs), and [Android host](samples/Greeter/Contoso.Greeter.AndroidApp/MainActivity.cs).

For calls in the other direction, declare a contract with `[ManagedService]`, implement it in the app, and register it with `AddManagedService<TContract, TImplementation>()`. The native handlers call the generated Swift or Kotlin client. Greeter includes a [working example of managed and native contracts](samples/Greeter/Contoso.Greeter/Contracts/GreeterContracts.cs).

## 7. Check contract changes with `bindery sync`

Once the project is in Git, compare a contract change against the last commit or a release tag before shipping it.

```sh
bindery sync
bindery sync --base v1.2.0
bindery sync --base main --fail-on-breaking
```

`sync` compares the working tree against `HEAD` by default. It reports compatible additions and breaking changes, such as a removed method or a new required field. Use `--fail-on-breaking` to make the check fail in CI when a breaking change is found. After changing a contract, regenerate and build to find native handlers that need updated signatures.

## 8. Ship the integration as a NuGet package

From the integration project directory, pack the library and register its output directory as a local feed. Add the source once per workspace.

```sh
dotnet pack -c Release -p:PackageVersion=1.0.0 -o ../packages
dotnet nuget add source "$PWD/../packages" --name acme-local \
  --configfile ../nuget.config
```

The package contains the integration assembly and native assets for the requested mobile targets. Publish it to a NuGet feed reachable by your app, with the matching `Bindery` package available to restore. The app can then replace its project reference with:

```xml
<PackageReference Include="Acme.Device" Version="1.0.0" />
```

The app keeps the same registration and service calls. The Bindery runtime restores transitively. App developers need the usual .NET mobile build tools for their target platform.

## AI coding agents

The [Bindery skill](skills/bindery/SKILL.md) guides coding agents working in .NET consumer projects through service changes, integration setup, and vendor SDK registration.

For Codex, run these commands from the root of your consumer repository. Replace `/path/to/Bindery` with the absolute path to your Bindery checkout.

```sh
mkdir -p .agents/skills
cp -R "/path/to/Bindery/skills/bindery" .agents/skills/
```

Open Codex in the consumer repository and ask in natural language, or prefix your request with `$bindery` to select the skill explicitly.

> Add a method to the existing battery service and implement it on iOS and Android.

## CLI reference

| Command | When to use it |
| --- | --- |
| `bindery doctor [--platform ios\|android]` | Check the SDK, workloads, and native toolchain. |
| `bindery init [--name …] [--prefix …] [--platform …]` | Create the configuration and native starting files. |
| `bindery add ios` / `bindery add android` | Add or update a native dependency. |
| `bindery generate [--framework …] [--configuration Release]` | Regenerate code and native projects from your contracts. |
| `bindery sync [--base …] [--fail-on-breaking]` | Review contract changes against a Git revision. |
| `bindery --help` | View the CLI's command and option list. |

Run project commands from a directory containing a single `.csproj`, or point them at your integration with `--project path/to/Acme.Device.csproj`.

### Troubleshooting

| Symptom | What to check |
| --- | --- |
| iOS build reports the wrong Xcode version | Check `xcodebuild -version` and select Xcode 27.2, or set `DEVELOPER_DIR` to that installation's `Contents/Developer` directory. |
| A call throws `NativeMethodNotImplementedException` | Replace the generated stub in the handler for the platform you are running. |
| A Swift or Kotlin handler stops compiling after a C# change | Regenerate, then update the handler to match the generated protocol. |
| Android restore misses a dependency registered by `bindery add` | Check the `Bindery.Dependencies.props` import in the integration project. |
| The app still runs the old implementation after repacking | Pack with a new version and update the app's reference, or restore from a fresh NuGet package cache. |

- [Battery sample](samples/Battery) for the complete integration and MAUI app.
- [Greeter sample](samples/Greeter) for vendor SDK integration and end-to-end checks.
- [Package consumer](samples/PackageConsumer) for an app that uses a packed integration.

### Returning a native view

A native service can return a view directly to a .NET iOS or Android app.

```csharp
[NativeService("firma")]
public interface IFirmaService
{
    [MainThread]
    Task<NativeView> CreaPannelloAsync();
}
```

Return a `UIView` from Swift or an `android.view.View` from Kotlin. The view can
be an instance of a private native subclass. The platform-specific C# caller
receives the original native object through `View` and can add it to its UI.
For example, on the iOS UI thread, when the handler returns a label:

```csharp
var result = await firma.CreaPannelloAsync();
var label = (UIKit.UILabel)result.View;
label.Text = "Firma qui";
container.AddSubview(label);
```

Android exposes `Android.Views.View` instead. The Greeter iOS and Android apps
both display a returned label and update its text from C#. Shared .NET projects
can declare the contract using `NativeView`. Only native services returning
`Task<NativeView>` directly can transfer a view.
