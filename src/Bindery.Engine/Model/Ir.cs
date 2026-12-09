using System.Collections.Immutable;

namespace Bindery.Engine.Model;

// The intermediate representation of an integration package's contracts.
// Produced by the analyzer, consumed by every generator, serializable for `sync`.

public enum ServiceKind { Native, Managed }

public enum MethodKind
{
    /// <summary><c>Task</c>: no return value.</summary>
    Void,
    /// <summary><c>Task&lt;T&gt;</c>.</summary>
    Value,
    /// <summary><c>IAsyncEnumerable&lt;T&gt;</c>.</summary>
    Stream,
}

public enum TypeKind
{
    Bool, String, Int32, Int64, Single, Double, Decimal, DateTime, DateTimeOffset, Guid, Bytes,
    Enum, Dto, List, Dictionary, NativeView,
}

public sealed record TypeRef(TypeKind Kind, bool Nullable = false, string? Name = null, TypeRef? Element = null)
{
    /// <summary>C# collection shape for List kinds: Array, List or ReadOnlyList.</summary>
    public string? CollectionShape { get; init; }

    public TypeRef NonNullable => this with { Nullable = false };

    public override string ToString() => Kind switch
    {
        TypeKind.Enum or TypeKind.Dto => Name!,
        TypeKind.List => $"[{Element}]",
        TypeKind.Dictionary => $"{{string:{Element}}}",
        _ => Kind.ToString(),
    } + (Nullable ? "?" : "");
}

public sealed record ParameterModel(string Name, TypeRef Type);

public sealed record MethodModel(
    string CSharpName,
    string Id,
    MethodKind Kind,
    TypeRef? Result,
    ImmutableArray<ParameterModel> Parameters,
    bool HasCancellationToken,
    bool MainThread,
    /// <summary>Returns <c>void</c> or a value: the native handler runs on the calling thread before the call returns.</summary>
    bool Synchronous = false);

public sealed record ServiceModel(
    ServiceKind Kind,
    string Name,
    string Id,
    string InterfaceName,
    string InterfaceFullName,
    string Namespace,
    ImmutableArray<MethodModel> Methods,
    bool IsPublic = true)
{
    public IEnumerable<MethodModel> AsynchronousMethods => Methods.Where(m => !m.Synchronous);
    public IEnumerable<MethodModel> SynchronousMethods => Methods.Where(m => m.Synchronous);

    /// <summary>Interface name without the leading <c>I</c>: <c>IPaymentService</c> → <c>PaymentService</c>.</summary>
    public string BaseName => Naming.WithoutInterfacePrefix(InterfaceName);
}

public sealed record PropertyModel(string CSharpName, string JsonName, TypeRef Type);

public sealed record DtoModel(
    string Name,
    string FullName,
    ImmutableArray<PropertyModel> Properties,
    /// <summary>Constructor parameters in order (by property C# name), or empty for initializer construction.</summary>
    ImmutableArray<string> ConstructorParameters,
    bool IsValueType);

public sealed record EnumModel(string Name, string FullName, ImmutableArray<string> Members);

public sealed record ModuleModel(
    string PackageId,
    string Prefix,
    string ModuleName,
    string RootNamespace,
    ImmutableArray<ServiceModel> Services,
    ImmutableArray<DtoModel> Dtos,
    ImmutableArray<EnumModel> Enums)
{
    public const int AbiVersion = 1;

    /// <summary>Name of the C registration entry point exported by the native module.</summary>
    public string RegisterFunction => "bnd_register_" + ModuleName.ToLowerInvariant();

    public string GeneratedNamespace => $"Bindery.Generated.{ModuleName}";

    public IEnumerable<ServiceModel> NativeServices => Services.Where(s => s.Kind == ServiceKind.Native);
    public IEnumerable<ServiceModel> ManagedServices => Services.Where(s => s.Kind == ServiceKind.Managed);
}
