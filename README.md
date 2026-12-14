# Bindery

**Write the contract in C#. Implement it in Swift and Kotlin. Call it from your .NET app.**

Bindery turns a C# interface into a typed .NET client and the native code that dispatches calls to your handlers. It generates the Xcode and Gradle projects, builds them through MSBuild, and packages the native libraries with your .NET integration.

This guide builds `Acme.Device`, a library that exposes battery status to an iOS or Android app. The complete implementation is in the [Battery sample](samples/Battery).

The [Bindery skill](skills/bindery/SKILL.md) describes the same workflow for coding agents working on consumer projects.

## 1. Prepare the mobile toolchain

- Use the .NET SDK in [global.json](global.json). Install the workloads for the targets your library already declares, for example `dotnet workload install ios android`. MAUI apps also need the MAUI workload.
- iOS builds use macOS and Xcode 27.2 with this SDK. The native projects target arm64 devices and Apple silicon simulators.
- Android builds use JDK 17+ and the Android SDK, including API 36 for Gradle. The Android workload reports missing SDK components and accepts `AndroidSdkDirectory` and `JavaSdkDirectory` when automatic discovery needs help.

MSBuild runs Bindery's build tools through `dotnet`. On Android the engine starts the pinned Gradle wrapper directly with the JDK, so the generated project needs only the wrapper JAR and properties to bootstrap Gradle. You can open the same project in Android Studio.

## 2. Add Bindery to your library

Add the NuGet package to the project in Rider, or run the following alongside the library's `.csproj`.

```sh
dotnet add package Bindery --version 0.3.0
```

For this repository's local feed, run `./samples/PackageConsumer/pack.sh` from the repository root. Add the absolute path to `artifacts/packages` to your workspace's NuGet sources. The repository samples already use it through [samples/nuget.config](samples/nuget.config).

Keep the library's existing target frameworks. For example, the Battery library uses `net11.0-ios` and `net11.0-android`, plus `net11.0` for platform-independent references to its contracts. Bindery reads the evaluated targets in each build.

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

## 4. Build and implement the native handlers

Use **Build** in Rider or run `dotnet build`. The first build creates `Bindery.xml` next to the project and generates the native project, glue and initial handler files for each mobile target. To build just one target, use `dotnet build -f net11.0-ios` or `dotnet build -f net11.0-android`.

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

Commit `Bindery.xml` and your native files, including the handlers and generated project files. Bindery recreates missing generated files and leaves unchanged files untouched. If a changed C# contract requires a new handler method or signature, the native compiler reports the mismatch during the build. Use normal library versioning and `[Obsolete]` to manage changes for consumers.

## 5. Declare native SDK dependencies in Bindery.xml

Place `Bindery.xml` beside the library's `.csproj`, edit it and build again. All relative `Path` values start at that directory. Absolute paths are accepted. Use repository-relative paths for files shared with other developers. Bindery uses local vendor files in place.

```xml
<Bindery>
  <Module Name="AcmeDevice" Prefix="acme.device" />
  <IOS MinimumVersion="15.0" Linkage="dynamic">
    <XCFramework Path="vendor/Analytics.xcframework" Redistribute="true" />
    <SwiftPackage Url="https://github.com/apple/swift-numerics" Version="1.1.1">
      <Product Name="RealModule" />
    </SwiftPackage>
  </IOS>
  <Android MinSdk="28">
    <Maven Group="io.noties.markwon" Artifact="core" Version="4.6.2" />
    <Maven Group="com.example" Artifact="sdk" Version="2.0.0" Repository="vendor" />
    <Library Path="vendor/analytics.aar" />
    <Library Path="vendor/crypto.jar" Redistribute="false" />
    <Repository Name="vendor" Url="https://maven.example.com/releases" Authenticated="true" />
    <PackageMapping Maven="androidx.annotation:annotation" Use="Xamarin.AndroidX.Annotation/1.11.0" />
  </Android>
</Bindery>
```

| Element | Attributes and defaults |
| --- | --- |
| `Module` | Optional `Name` and `Prefix` default to values derived from the package ID. |
| `IOS` | Optional `MinimumVersion` defaults to `15.0`. The generated bridge uses `Linkage="dynamic"`. Static vendor XCFrameworks are supported. |
| `XCFramework` | Required `Path`. `Redistribute` defaults to `true`. Build checks slices, linkage and privacy manifest. With `false`, the consuming app supplies a dynamic framework. A static framework is linked into the bridge, so packing it with `false` is an error. |
| `SwiftPackage` | Required `Url`, minimum `Version` and at least one `Product Name="…"`. Xcode resolves the products. |
| `Android` | Optional `MinSdk` defaults to `28`. Set the .NET target's supported OS version to match your app and its native requirements. |
| `Maven` | Required `Group`, `Artifact` and `Version`. Optional `Repository` selects `Google`, `MavenCentral` or a declared repository for this coordinate. `Redistribute` defaults to `true` and applies to this artifact. Gradle also resolves transitive artifacts. |
| `Library` | Required `Path` to a local AAR or JAR. `Redistribute` defaults to `true`. Declare any dependencies of local binaries separately. The consuming app supplies libraries marked `false`. |
| `Repository` | Required `Name` and absolute `Url`. `Authenticated` defaults to `false`. For `true`, configure Gradle properties `<Name>Username` and `<Name>Password` in your user Gradle setup. |
| `PackageMapping` | Required `Maven="group:artifact"` and `Use`. Use a restored NuGet ID, an exact `ID/version`, `maven` to force the Maven artifact, or `ignore` to have the app supply it separately. |

Android resolves Maven dependencies **after** NuGet restore. It uses bindings already restored for the library's Android target where the .NET for Android package map or an explicit mapping identifies them. Other artifacts travel as native Android libraries and are callable from Kotlin. AndroidX, Kotlin, and other dependencies that previously received automatic NuGet references expose C# binding APIs when the integration declares the corresponding NuGet package. Add those package references to the integration project if you use their C# APIs or share the same Java classes with the app. A package that already embeds an artifact can conflict with a binding added only in the app. Repack the integration with the shared binding restored there as well.

### Migrating an existing integration

Build once with the new package. If `Bindery.xml` is missing, Bindery imports `bindery.json`, including custom module and platform settings, and converts legacy paths relative to `native/apple` and `native/android`. The JSON stays on disk and `Bindery.xml` takes precedence on subsequent builds. Review and commit the XML. Move any binding packages you still use from the old generated dependencies file to explicit `PackageReference` items, then delete the old `Bindery.Dependencies.props` import and file.

You can remove older generated `native/android/gradlew` and `native/android/gradlew.bat` files if your own workflows do not call them.

The [Greeter integration](samples/Greeter/Contoso.Greeter/Bindery.xml) has examples for both platforms. It uses Markwon from Maven and shares AndroidX Annotation with its restored binding package.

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

## 7. Ship the integration as a NuGet package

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

### Troubleshooting

| Symptom | What to check |
| --- | --- |
| iOS build reports the wrong Xcode version | Check `xcodebuild -version` and select Xcode 27.2, or set `DEVELOPER_DIR` to that installation's `Contents/Developer` directory. |
| A call throws `NativeMethodNotImplementedException` | Replace the generated stub in the handler for the platform you are running. |
| A Swift or Kotlin handler stops compiling after a C# change | Update the handler to match the generated protocol and build again. |
| A mapping requires a missing NuGet package | Add the indicated Android package reference to the integration library and build again. |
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
