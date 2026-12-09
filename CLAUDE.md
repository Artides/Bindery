# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

Bindery is a contract-first interop framework for .NET 11: C# interfaces are the single source of truth, and the build generates the C# proxies plus the Swift and Kotlin sides. Design, decisions (D1–D21), risks and roadmap live in `docs/design.md` (Italian); progress per milestone criterion is tracked in `docs/piano.md`, with one outcome note per milestone (`docs/mN-esito.md`). Docs are written in Italian; code, comments and identifiers in English.

**Keep `docs/piano.md` current as the implementation progresses**, in the same change as the work itself:
- Tick each criterion when it is verified: `[x]` done, `[~]` done with a caveat (say what is missing).
- Move the "Punto attuale" line and the milestone status table forward.
- Record new open decisions under "Decisioni aperte", and pending manual checks under "Verifiche manuali in sospeso".
- When a milestone closes, write its `docs/mN-esito.md` and link it from the table.

Standing decisions from the project owner: Mono is retired (CoreCLR only, NativeAOT where the design says so); the generated `.xcodeproj` is committed to git; git is the only versioning (no snapshot file — `sync` diffs contracts against a git revision).

## Environment

- .NET SDK 11.0.100 (`global.json`), workloads `ios`, `android`, `maui`. Tests use Microsoft.Testing.Platform (set in `global.json`).
- **Every Apple build needs Xcode 27.2** (older ones are rejected by the iOS workload). It is installed as `/Applications/Xcode 27.2.app` and is the selected Xcode; if `xcodebuild -version` says otherwise, `export DEVELOPER_DIR="/Applications/Xcode 27.2.app/Contents/Developer"`.
- Android: SDK in `~/Library/Android/sdk`, JDK 17+; Gradle is downloaded by the wrapper (8.14.5, AGP 8.13.2, Kotlin 2.2.10). Emulators: use the **Pixel_7** AVD (API 33) or `NH_Trace_API_28_Play` (API 28); never the Pixel_10_Pro, which another session uses. `run-emu.sh` takes the first adb device by default, so always set `BINDERY_ADB_SERIAL`.
- Apple slices are arm64 only (device + Apple silicon simulator); `iossimulator-x64` is unsupported.
- `TreatWarningsAsErrors` is on repo-wide.

## Commands

```sh
dotnet build Bindery.slnx                                   # everything, including the iOS samples
dotnet test --solution Bindery.Tests.slnf                   # all unit tests (.NET + Swift and Kotlin codec tests)
dotnet test --project tests/Bindery.Runtime.Tests -- --filter-method "*SlowConsumer*"   # single test
BINDERY_UPDATE_GOLDEN=1 dotnet test --project tests/Bindery.Engine.Tests              # regenerate golden files, then review the diff
native/apple/BinderyCore/run-tests.sh                       # Swift codec tests alone
native/android/BinderyCore/run-tests.sh                     # Kotlin codec tests alone (JVM, against Golden/kotlin)
samples/Greeter/run-sim.sh <Debug|Release> <App|MauiApp|Consumer>   # end-to-end self-tests on an iOS simulator (exit code = result)
BINDERY_ADB_SERIAL=emulator-5560 samples/Greeter/run-emu.sh <Debug|Release> <AndroidApp|MauiApp|Consumer>   # same on an Android emulator
dotnet publish samples/Greeter/Contoso.Greeter.App -c Release -r ios-arm64 -p:SampleAot=true -p:EnableCodeSigning=false   # NativeAOT check
samples/PackageConsumer/pack.sh                             # packs Bindery, dotnet-bindery, Contoso.Greeter into artifacts/packages
samples/Vendor/build.sh                                     # rebuilds the stand-in vendor XCFrameworks (samples/Vendor/out)
samples/Vendor/android/build.sh                             # rebuilds the stand-in vendor AAR and JAR (samples/Vendor/out/android)
dotnet src/Bindery.Engine/bin/Debug/net11.0/Bindery.Engine.dll <init|generate|sync|add|doctor> --project <dir>   # CLI from source
```

- Never run `dotnet test` on `Bindery.slnx`: for any project with a mobile TFM (even a library) the CLI asks for a device. Use `Bindery.Tests.slnf`.
- Don't pass `-p:PublishAot=true` on the command line: as a global property it reaches the `net11.0` builds of multi-targeted libraries during restore (NETSDK1203). Set it in the app project (the sample uses `-p:SampleAot=true`).
- The tracked Battery and Greeter package consumer samples restore from `artifacts/packages` into its own cache (`artifacts/consumer-packages`): packages use the version in `Directory.Build.props`, so rerun `pack.sh` (which empties that cache) after changing anything packaged. To try the tool, install it with `--tool-path` and `NUGET_PACKAGES` pointing to a scratch directory, for the same reason.
- `run-sim.sh` picks the newest iPhone simulator except "iPhone Duo" (its stdout forwarding breaks after a pending alert), or `BINDERY_SIM_UDID`; on iOS 27 `simctl openurl` shows a confirmation alert, so URL tests open the URL from inside the app instead.

## Architecture

**Data flow.** A consumer calls a generated C# proxy → `BinderyMessenger` (Bindery.dll) encodes a JSON envelope → platform transport → native core (`BinderyCore` Swift framework) routes by Service ID to a generated dispatcher → the user's handler. A synchronous contract method (returns `void` or a value) travels as `call` instead of `req`: the core runs the handler on the thread that called `send` and delivers `res` before `send` returns (`BinderySynchronousDispatcher`, `BinderyMainThread.sync` for `[MainThread]`); never implement it as an async request plus a blocking wait. `BinderyHost.Start()` creates the messenger without a container; `AddBindery(host)` lets the container adopt it. Replies, stream events (`evt`/`end`), cancellations and reverse calls (native → `[ManagedService]` in C#) travel over the same envelope, protocol v1: `{"v":1,"t":"req|call|res|cancel|evt|end","id":N,"svc":"prefix/name","m":"method","s":status,"e":error,"p":payload}`.

**Fixed native surface (ABI 1).** iOS: only `bnd_initialize(host*)` and `bnd_send(bytes, len)` plus one `[UnmanagedCallersOnly]` callback (`src/Bindery/Platforms/iOS/AppleTransport.cs` ↔ `native/apple/BinderyCore/Sources/Bridge.swift`). Each generated module exports `bnd_register_<module>()`, called through `LibraryImport` by the generated `IBinderyModule`. Do not add C functions: new features go through the protocol (e.g. host lifecycle events are requests to the reserved service `bindery/lifecycle`, handled in `Lifecycle.swift`). Android (`Platforms/Android/AndroidTransport.cs` ↔ `native/android/BinderyCore/.../BinderyCore.kt`): hand-written JNI to `dev.bindery.core.BinderyCore.initialize(Context,int)` and `send(byte[])`, plus `external onMessage(byte[])` bound with `RegisterNatives` to an `[UnmanagedCallersOnly]` method; each module has a `BinderyRegistration.register()` reached through JNI (`AndroidModules.Register`).

**Projects.**
- `src/Bindery` — messenger, envelope, `BinderyJson` codec helpers, exceptions, DI (`AddBindery`, `AddManagedService`), `BinderyLifecycle` (host forwarding with a pre-container buffer). Multi-targets `net11.0;net11.0-ios;net11.0-android`; its iOS build runs `native/apple/BinderyCore/build.sh` and packs `BinderyCore.xcframework` into a `.resources.zip` sidecar; its Android build builds `native/android/BinderyCore` as an `AndroidGradleProject` and packs `bindery-core.aar` (Kotlin stdlib and coroutines come from NuGet, compileOnly in Gradle: D16).
- `src/Bindery.Engine` — single executable (`bindery`, also the `dotnet-bindery` tool) used both by the build and as CLI: Roslyn `ContractAnalyzer` → IR (`Model/Ir.cs`) → generators (`CSharpGenerator`, `SwiftGenerator`, `XcodeProjectGenerator`, `KotlinGenerator`, `GradleProjectGenerator`). `Native/AndroidDependencies.cs` backs `add android`: Gradle resolves the Maven closure, components that .NET for Android maps to NuGet (the cached `microsoft-packages-*.json` behind XA4242) become PackageReferences at the newest stable version with the same major, the rest `AndroidMavenLibrary Bind=false`; the integration project imports and commits `native/android/Bindery.Dependencies.props`. Diagnostics are `BNDxxxx` codes printed in MSBuild canonical format (ranges: 1xxx analysis, 2xxx generators, 3xxx host, 4xxx dependencies, 5xxx CLI, 9xxx runtime). `generate` and `sync` have two forms: with `--project-dir` (from an MSBuild response file) they do the work; from the CLI they run the `BinderyCliGenerate`/`BinderyCliSync` targets of the project with `dotnet msbuild`, so the CLI sees the same sources and references as the build. `sync` compares the IR with the contracts at a git revision (`ContractDiff`); `doctor` reads the machine through `IDoctorProbe`.
- `src/Bindery/MSBuild` (packed by `Bindery.csproj` in the `Bindery` package with the Engine under `tools/`) — MSBuild integration activated by a direct package reference in the *integration project* (a library containing contracts + `native/`). `BinderyGenerate` runs the Engine once with a response file before `MaciOSPrepareForBuild`, then `BinderyIncludeGenerated` adds `obj/.../bindery/*.g.cs` and an `XcodeProject` item so the iOS workload archives the module framework. `Bindery.NativeResources.targets` calls the workload's `CreateBindingResourcePackage` task directly, because the workload only does it for binding projects. On Android the generated Gradle project (`native/android`, module `bridge`) is an `AndroidGradleProject` item; every `AndroidLibrary` item needs `Visible` metadata (the workload batches on it, MSB4096), and `native/**` is in `DefaultItemExcludes` because .NET for Android globs `*.jar`/`*.aar`.
- `src/Bindery/MSBuild/buildTransitive` — ships the source for `builder.UseBinderyLifecycle()` to MAUI apps on iOS and Android. Call it in `MauiProgram` before `Build()` to register URL and intent forwarding.
- `native/apple/BinderyCore` — Swift core (router, cancellation, streams, `BinderyContext` UI helpers, lifecycle hub), built with library evolution; only `.swiftinterface` is shipped.
- `native/android/BinderyCore` — Kotlin core, same roles (coroutines and `Flow`, org.json codec helpers in `BinderyJson`, `BinderyContext` with current activity, activity results and permissions through a transparent `BinderyResultActivity`, `BinderyInitProvider`).

**Integration project layout** (see `samples/Greeter/Contoso.Greeter`): contracts in C#; Android: `native/android/` holds the generated Gradle project (wrapper, `settings.gradle.kts`, `bridge/build.gradle.kts`, `bridge/src/main/kotlin/generated/` rewritten every build) and the user-owned `bridge/src/main/kotlin/handlers/*.kt`, `AndroidManifest.xml`, `consumer-rules.pro`, plus `libs/` and `Bindery.Dependencies.props` from `bindery add android`; `native/android/.bindery/` holds the core jar extracted from the Bindery package (ignored). Apple: `native/apple/Generated/` is rewritten every build and git-ignored; `native/apple/Handlers/*.swift`, `User.xcconfig`, `PrivacyInfo.xcprivacy` are scaffolded once and then owned by the user; `<Module>.xcodeproj` (including `project.xcworkspace/xcshareddata/swiftpm/Package.resolved`, which pins Swift packages) and `Bindery.xcconfig` are generated and committed; vendor XCFrameworks are copied by `bindery add ios` into `native/apple/Frameworks/` and committed: static ones are linked into the module, dynamic ones are listed in `obj/.../bindery/native-references.txt` and travel as `NativeReference` in the package's `.resources` sidecar; `native/apple/.bindery/` holds the core xcframework extracted from the Bindery package (ignored). Contract signature changes surface as Swift compile errors in the handler.

**Samples consume Bindery from source**: `samples/Directory.Build.props` points `BinderyEngineCommand` at the freshly built Engine, and integration projects import the Sdk targets directly and reference the Engine with `ReferenceOutputAssembly=false`. The self-tests in `samples/Greeter/Shared/SelfTests.cs` are shared by the .NET for iOS app and the MAUI app and print `BINDERY_TEST <name>: PASS|FAIL`.

**Tests.**
- `tests/Bindery.Engine.Tests` compiles contract source in memory against the real Runtime attributes, compares generator output with `Golden/` (C#, Swift, Xcode, Kotlin, Gradle), compiles the generated C# with Roslyn, and runs the Swift and Kotlin codec tests (which compile against `Golden/swift/BinderyModels.swift` and `Golden/kotlin/BinderyModels.kt`).
- `tests/Bindery.Runtime.Tests` drives the messenger through `FakeTransport`. It runs non-parallel (`xunit.runner.json`) because `BinderyLifecycle` is process-wide static state.

`spikes/m0/` is throwaway M0 code. Keep it, but don't build on it.
