# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

Bindery is a contract-first interop framework for .NET 10: C# interfaces are the single source of truth, and the build generates the C# proxies plus the Swift and Kotlin sides. Design, decisions (D1–D21), risks and roadmap live in `docs/design.md` (Italian); progress per milestone criterion is tracked in `docs/piano.md`, with one outcome note per milestone (`docs/mN-esito.md`). Design and milestone notes are in Italian. The README, skill, code, comments and identifiers are in English.

**Keep `docs/piano.md` current as the implementation progresses**, in the same change as the work itself:
- Tick each criterion when it is verified: `[x]` done, `[~]` done with a caveat (say what is missing).
- Move the "Punto attuale" line and the milestone status table forward.
- Record new open decisions under "Decisioni aperte", and pending manual checks under "Verifiche manuali in sospeso".
- When a milestone closes, write its `docs/mN-esito.md` and link it from the table.

Standing decisions from the project owner: sample apps use the workload default runtime, with NativeAOT available in the Greeter iOS app; the generated `.xcodeproj` is committed to git; library authors own contract compatibility and API versioning. The native compilers report handler signatures that no longer match their contracts.

## Environment

- .NET SDK 10.0.404 (`global.json`), workloads `ios`, `android`, `maui`. Tests use Microsoft.Testing.Platform (set in `global.json`).
- **Every Apple build needs Xcode 27.2** (older ones are rejected by the iOS workload). It is installed as `/Applications/Xcode 27.2.app` and is the selected Xcode; if `xcodebuild -version` says otherwise, `export DEVELOPER_DIR="/Applications/Xcode 27.2.app/Contents/Developer"`.
- Android: SDK in `~/Library/Android/sdk`, JDK 17+; Gradle is downloaded by the wrapper (8.14.5, AGP 8.13.2, Kotlin 2.2.10). Emulators: use the **Pixel_7** AVD (API 33) or `NH_Trace_API_28_Play` (API 28); never the Pixel_10_Pro, which another session uses. `run-emu.sh` takes the first adb device by default, so always set `BINDERY_ADB_SERIAL`.
- Apple slices are arm64 only (device + Apple silicon simulator); `iossimulator-x64` is unsupported.
- `TreatWarningsAsErrors` is on repo-wide.

## Commands

```sh
samples/PackageConsumer/pack.sh                             # bootstrap the repository feed for the samples
dotnet build Bindery.slnx                                   # includes samples that restore from that feed
dotnet test --solution Bindery.Tests.slnf                   # all unit tests (.NET + Swift and Kotlin codec tests)
dotnet test --project tests/Bindery.Runtime.Tests -- --filter-method "*SlowConsumer*"   # single test
BINDERY_UPDATE_GOLDEN=1 dotnet test --project tests/Bindery.Engine.Tests              # regenerate golden files, then review the diff
native/apple/BinderyCore/run-tests.sh                       # Swift codec tests alone
native/android/BinderyCore/run-tests.sh                     # Kotlin codec tests alone (JVM, against Golden/kotlin)
samples/Greeter/run-sim.sh <Debug|Release> <App|MauiApp|Consumer>   # end-to-end self-tests on an iOS simulator (exit code = result)
BINDERY_ADB_SERIAL=emulator-5560 samples/Greeter/run-emu.sh <Debug|Release> <AndroidApp|MauiApp|Consumer>   # same on an Android emulator
dotnet publish samples/Greeter/Contoso.Greeter.App -c Release -r ios-arm64 -p:SampleAot=true -p:EnableCodeSigning=false   # NativeAOT check
samples/Vendor/build.sh                                     # rebuilds the stand-in vendor XCFrameworks (samples/Vendor/out)
samples/Vendor/android/build.sh                             # rebuilds the stand-in vendor AAR and JAR (samples/Vendor/out/android)
```

- Never run `dotnet test` on `Bindery.slnx`: for any project with a mobile TFM (even a library) the test runner can ask for a device. Use `Bindery.Tests.slnf`.
- Don't pass `-p:PublishAot=true` on the command line: as a global property it reaches the `net10.0` builds of multi-targeted libraries during restore (NETSDK1203). Set it in the app project (the sample uses `-p:SampleAot=true`).
- Battery and Greeter use a direct `Bindery.Native` package reference and restore from `artifacts/packages` via `samples/nuget.config`. `pack.sh` builds `Bindery.Native` first, then packs `Contoso.Greeter` for the separate consumer. The samples use `artifacts/consumer-packages` as their NuGet cache. When verifying new package contents, use a new version or a fresh restore cache.
- `run-sim.sh` picks the newest iPhone simulator except "iPhone Duo" (its stdout forwarding breaks after a pending alert), or `BINDERY_SIM_UDID`; on iOS 27 `simctl openurl` shows a confirmation alert, so URL tests open the URL from inside the app instead.

## Architecture

**Data flow.** A consumer calls a generated C# proxy → `BinderyMessenger` (Bindery.dll) encodes a JSON envelope → platform transport → native core (`BinderyCore` Swift framework) routes by Service ID to a generated dispatcher → the user's handler. A synchronous contract method (returns `void` or a value) travels as `call` instead of `req`: the core runs the handler on the thread that called `send` and delivers `res` before `send` returns (`BinderySynchronousDispatcher`, `BinderyMainThread.sync` for `[MainThread]`); never implement it as an async request plus a blocking wait. `BinderyHost.Start()` creates the messenger without a container; `AddBindery(host)` lets the container adopt it. Replies, stream events (`evt`/`end`), cancellations and reverse calls (native → `[ManagedService]` in C#) travel over the same envelope, protocol v1: `{"v":1,"t":"req|call|res|cancel|evt|end","id":N,"svc":"prefix/name","m":"method","s":status,"e":error,"p":payload}`.

**Fixed native surface (ABI 1).** iOS: only `bnd_initialize(host*)` and `bnd_send(bytes, len)` plus one `[UnmanagedCallersOnly]` callback (`src/Bindery/Platforms/iOS/AppleTransport.cs` ↔ `native/apple/BinderyCore/Sources/Bridge.swift`). Each generated module exports `bnd_register_<module>()`, called through `LibraryImport` by the generated `IBinderyModule`. Do not add C functions: new features go through the protocol (e.g. host lifecycle events are requests to the reserved service `bindery/lifecycle`, handled in `Lifecycle.swift`). Android (`Platforms/Android/AndroidTransport.cs` ↔ `native/android/BinderyCore/.../BinderyCore.kt`): hand-written JNI to `dev.bindery.core.BinderyCore.initialize(Context,int)` and `send(byte[])`, plus `external onMessage(byte[])` bound with `RegisterNatives` to a rooted delegate; each module has a `BinderyRegistration.register()` reached through JNI (`AndroidModules.Register`).

**Projects.**
- `src/Bindery` — messenger, envelope, `BinderyJson` codec helpers, exceptions, DI (`AddBindery`, `AddManagedService`), `BinderyLifecycle` (host forwarding with a pre-container buffer). Multi-targets `net10.0;net10.0-ios;net10.0-android`; its iOS build uses the engine to compile and pack `BinderyCore.xcframework` into a `.resources.zip` sidecar. Its Android build uses the engine to assemble `native/android/BinderyCore` with Gradle and packs `bindery-core.aar` (Kotlin stdlib and coroutines come from NuGet, compileOnly in Gradle: D16).
- `src/Bindery.Engine` — build-time executable shipped in the `Bindery.Native` NuGet. MSBuild invokes it with a response file. Roslyn's `ContractAnalyzer` produces the IR (`Model/Ir.cs`) used by the C#, Swift, Kotlin, Xcode, and Gradle generators. It reads `Bindery.xml` and migrates legacy configuration when needed. On Android, `Native/AndroidDependencies.cs` resolves the Maven graph through Gradle after NuGet restore. It checks the Android target in `project.assets.json` for binding packages and passes selected artifacts to the workload before library collection. Direct Maven declarations are selected by default. Transitives require an explicit `Use="maven"` mapping to be bundled. Move shared AndroidX references into the integration project's NuGet graph and align their versions with the MAUI app. An XML `PackageMapping` checks the restored binding. Set NuGet versions in project references or `Directory.Packages.props`.
- `src/Bindery/MSBuild` (packed by `Bindery.csproj` in the `Bindery.Native` package with the Engine under `tools/`) — MSBuild integration activated by a direct package reference in the *integration project* (a library containing contracts + `native/`). `BinderyGenerate` runs the Engine once with a response file before `MaciOSPrepareForBuild`, then `BinderyIncludeGenerated` adds `obj/.../bindery/*.g.cs` and an `XcodeProject` item so the iOS workload archives the module framework. `Bindery.NativeResources.targets` calls the workload's `CreateBindingResourcePackage` task directly, because the workload only does it for binding projects. On Android the engine starts Gradle through Java to assemble the generated project (`native/android`, module `bridge`). MSBuild includes the resulting AAR as an `AndroidLibrary` item with `Visible` metadata (the workload batches on it, MSB4096), and `native/**` is in `DefaultItemExcludes` because .NET for Android globs `*.jar`/`*.aar`.
- `src/Bindery/MSBuild/buildTransitive` — ships the source for `builder.UseBinderyLifecycle()` to MAUI apps on iOS and Android. Call it in `MauiProgram` before `Build()` to register URL and intent forwarding.
- `native/apple/BinderyCore` — Swift core (router, cancellation, streams, `BinderyContext` UI helpers, lifecycle hub), built with library evolution; only `.swiftinterface` is shipped.
- `native/android/BinderyCore` — Kotlin core, same roles (coroutines and `Flow`, org.json codec helpers in `BinderyJson`, `BinderyContext` with current activity, activity results and permissions through a transparent `BinderyResultActivity`, `BinderyInitProvider`).

**Integration project layout** (see `samples/Greeter/Contoso.Greeter`): keep C# contracts and `Bindery.xml` beside the integration project. Local dependency paths resolve from that directory. The first build creates the native projects and handler stubs. Preserve developer-owned Swift and Kotlin handlers, `User.xcconfig`, `PrivacyInfo.xcprivacy`, `AndroidManifest.xml`, and `consumer-rules.pro`. The engine updates generated files only when their content changes. Commit generated project files and SwiftPM's `Package.resolved`. Generated source directories and extracted native cores under `.bindery/` are ignored. Dynamic vendor XCFrameworks marked for redistribution travel in the `.resources` sidecar. Static vendor XCFrameworks link into the module.

**Sample verification.** The Greeter self-tests in `samples/Greeter/Shared/SelfTests.cs` are shared across the .NET mobile, MAUI, and package consumer apps. They print `BINDERY_TEST <name>: PASS|FAIL`. Follow the [Bindery skill](skills/bindery/SKILL.md) for consumer tasks and the [README](README.md) for the public workflow.

**Tests.**
- `tests/Bindery.Engine.Tests` compiles contract source in memory against the real Runtime attributes, compares generator output with `Golden/` (C#, Swift, Xcode, Kotlin, Gradle), compiles the generated C# with Roslyn, and runs the Swift and Kotlin codec tests (which compile against `Golden/swift/BinderyModels.swift` and `Golden/kotlin/BinderyModels.kt`).
- `tests/Bindery.Runtime.Tests` drives the messenger through `FakeTransport`. It runs non-parallel (`xunit.runner.json`) because `BinderyLifecycle` is process-wide static state.

`spikes/m0/` is throwaway M0 code. Keep it, but don't build on it.
