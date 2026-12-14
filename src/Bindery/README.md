# Bindery.Native

Bindery lets .NET apps call Swift and Kotlin APIs through C# interfaces. Define a contract in a .NET integration library, then implement it in Swift for iOS or Kotlin for Android. During the build, MSBuild generates the typed C# proxies, native bridges, and Xcode or Gradle projects.

## Get started

Add a direct package reference from your integration library:

```sh
dotnet add package Bindery.Native
```

Define your service interface, configure the integration in `Bindery.xml`, and build the library to generate the native projects. Implement the native handlers, then reference the integration library from your app and call the service through its C# interface.

Bindery supports synchronous calls, async methods, cancellable streams, and calls from native code back into .NET. You can declare Swift packages, XCFrameworks, Maven artifacts, and local AAR or JAR files in `Bindery.xml`.

## Android Maven dependencies

Bindery redistributes directly declared Maven artifacts by default. To bundle a transitive artifact, select it with `<PackageMapping Maven="group:artifact" Use="maven" />`. The app or its NuGet bindings supply the other transitives required at runtime.

## Build requirements

- .NET 10 SDK and the .NET workload for your target platform.
- iOS builds require macOS and Xcode 27.2.
- Android builds require JDK 17 or later and the Android SDK.
- MAUI apps also require the MAUI workload.

Follow the [Battery integration walkthrough](https://artides.github.io/Bindery/documentation.html#first-integration) for a complete example. See the [toolchain requirements](https://artides.github.io/Bindery/documentation.html#requirements) and [source repository](https://github.com/Artides/Bindery) for more details.
