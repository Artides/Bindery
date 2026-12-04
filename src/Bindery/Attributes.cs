namespace Bindery;

/// <summary>Declares a contract implemented natively (Swift, Kotlin) and called from .NET.</summary>
[AttributeUsage(AttributeTargets.Interface, Inherited = false)]
public sealed class NativeServiceAttribute(string name) : Attribute
{
    /// <summary>Service name; the Service ID is <c>&lt;prefix&gt;/&lt;name&gt;</c>.</summary>
    public string Name { get; } = name;
}

/// <summary>Declares a contract implemented in .NET and called from native code.</summary>
[AttributeUsage(AttributeTargets.Interface, Inherited = false)]
public sealed class ManagedServiceAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}

/// <summary>Overrides the Method ID (default: method name without <c>Async</c>, camelCase).</summary>
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class NativeMethodAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}

/// <summary>The native handler runs on the main thread (<c>@MainActor</c>, <c>Dispatchers.Main.immediate</c>).</summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Interface, Inherited = false)]
public sealed class MainThreadAttribute : Attribute;

/// <summary>Overrides the Service ID prefix (default: PackageId in lower case).</summary>
[AttributeUsage(AttributeTargets.Assembly, Inherited = false)]
public sealed class BinderyModuleAttribute(string prefix) : Attribute
{
    public string Prefix { get; } = prefix;
}
