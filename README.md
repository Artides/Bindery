# Bindery
A contract-first native interoperability framework for .NET, featuring type-safe platform channels, automated code generation, native SDK integration, and seamless build tooling.

Add the `Bindery` NuGet package to the project that declares the binding
contracts. It contains the runtime, native assets and build-time generator.
Apps that reference the integration project receive the runtime transitively.
The optional `dotnet-bindery` tool provides the CLI.

## MAUI lifecycle events

In an iOS or Android MAUI app, register Bindery's URL and intent forwarding in
`MauiProgram`, before `builder.Build()`.

```csharp
using Bindery;

// Inside CreateMauiApp
builder.UseMauiApp<App>().UseBinderyLifecycle();
```

The `Bindery` NuGet package supplies the extension as C# source. If
migrating from `Bindery.Maui`, remove that package reference and add the call
above. Keep registering your Bindery modules in `builder.Services`. For iOS
push notifications, forward the corresponding callbacks from
`MauiUIApplicationDelegate` to `BinderyLifecycle`.

## Source layout and packages

| Project | Package | Contents |
| --- | --- | --- |
| `src/Bindery/Bindery.csproj` | `Bindery` | `Bindery.dll`, native assets, MSBuild integration and the published Engine |
| `src/Bindery.Engine/Bindery.Engine.csproj` | `dotnet-bindery` | Optional .NET tool exposing the `bindery` command |

The package project owns the runtime and the files under `src/Bindery/MSBuild`.
NuGet imports `build/Bindery.props` for direct references and
`buildTransitive/Bindery.targets` for direct and transitive references. The
props file enables contract generation in the integration project. The
transitive target adds the lifecycle extension to Android and iOS MAUI apps.
The generator runs on the build host from `tools/`.
[NuGet build imports](https://learn.microsoft.com/en-us/nuget/concepts/msbuild-props-and-targets)

Android's workload packages the core AAR alongside `Bindery.dll` under the
Android TFM in `lib/`. The iOS workload consumes the XCFramework from
`Bindery.resources.zip` alongside the iOS assembly.
[Android build items](https://learn.microsoft.com/en-us/dotnet/android/building-apps/build-items) ·
[iOS binding resources](https://learn.microsoft.com/en-us/dotnet/ios/building-apps/build-properties#compressbindingresourcepackage)

Projects with generated Android vendor dependencies import their own
`native/android/Bindery.Dependencies.props` in the project file. This makes
the vendor package references available during restore.

Run `samples/PackageConsumer/pack.sh` on macOS with Xcode 27.2 and the
.NET Android and iOS workloads. It packs both Bindery packages and
`Contoso.Greeter` into `artifacts/packages`. The tracked Battery sample
uses that feed when building the main solution. The Greeter NuGet consumer
builds separately. Battery references `Acme.Device` as a source project.
For a scratch feed, pass an absolute output directory to `pack.sh` and
restore consumers with a NuGet configuration pointing to that feed and
a fresh `NUGET_PACKAGES` directory. The private `localsamples/` directory
is ignored by Git and excluded from the main solution.
