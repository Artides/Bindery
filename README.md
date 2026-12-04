# Bindery
A contract-first native interoperability framework for .NET, featuring type-safe platform channels, automated code generation, native SDK integration, and seamless build tooling.

## MAUI lifecycle events

In an iOS or Android MAUI app, register Bindery's URL and intent forwarding in
`MauiProgram`, before `builder.Build()`.

```csharp
using Bindery;

// Inside CreateMauiApp
builder.UseMauiApp<App>().UseBinderyLifecycle();
```

The `Bindery.Runtime` NuGet package supplies the extension as C# source. If
migrating from `Bindery.Maui`, remove that package reference and add the call
above. Keep registering your Bindery modules in `builder.Services`. For iOS
push notifications, forward the corresponding callbacks from
`MauiUIApplicationDelegate` to `BinderyLifecycle`.
