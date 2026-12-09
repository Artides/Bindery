using System.Collections.Immutable;
using Bindery.Engine.Model;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using TypeKind = Bindery.Engine.Model.TypeKind;
using MethodKind = Bindery.Engine.Model.MethodKind;

namespace Bindery.Engine.Analysis;

public sealed record AnalysisInput(
    string PackageId,
    string? PrefixOverride,
    string? ModuleNameOverride,
    string RootNamespace,
    IReadOnlyList<string> SourceFiles,
    IReadOnlyList<string> References,
    IReadOnlyList<string> Defines,
    bool NullableEnabled = true,
    IReadOnlyDictionary<string, string>? InMemorySources = null);

/// <summary>Reads the C# contracts with Roslyn and builds the IR (§5.3). Produces BND1xxx diagnostics.</summary>
public sealed class ContractAnalyzer
{
    private const string NativeServiceAttr = "Bindery.NativeServiceAttribute";
    private const string ManagedServiceAttr = "Bindery.ManagedServiceAttribute";
    private const string NativeMethodAttr = "Bindery.NativeMethodAttribute";
    private const string MainThreadAttr = "Bindery.MainThreadAttribute";
    private const string ModuleAttr = "Bindery.BinderyModuleAttribute";

    private readonly DiagnosticBag _diagnostics;
    private readonly Dictionary<string, DtoModel?> _dtos = new(StringComparer.Ordinal);
    private readonly Dictionary<string, EnumModel> _enums = new(StringComparer.Ordinal);
    private Compilation _compilation = null!;

    public ContractAnalyzer(DiagnosticBag diagnostics) => _diagnostics = diagnostics;

    public static Compilation CreateCompilation(AnalysisInput input)
    {
        var parse = new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols: input.Defines);
        var trees = new List<SyntaxTree>();
        // Compile items that later build steps generate (e.g. the Android resource designer) may not exist yet:
        // they never contain contracts.
        foreach (var file in input.SourceFiles.Where(File.Exists))
            trees.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(file), parse, path: file));
        if (input.InMemorySources is not null)
            foreach (var (path, text) in input.InMemorySources)
                trees.Add(CSharpSyntaxTree.ParseText(text, parse, path: path));
        var refs = input.References.Where(File.Exists).Select(r => MetadataReference.CreateFromFile(r));
        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
            nullableContextOptions: input.NullableEnabled ? NullableContextOptions.Enable : NullableContextOptions.Disable);
        return CSharpCompilation.Create("BinderyContracts", trees, refs, options);
    }

    public ModuleModel? Analyze(AnalysisInput input) => Analyze(input, CreateCompilation(input));

    public ModuleModel? Analyze(AnalysisInput input, Compilation compilation)
    {
        _compilation = compilation;
        if (compilation.GetTypeByMetadataName(NativeServiceAttr) is null)
        {
            _diagnostics.Error(Codes.RuntimeNotFound, "Bindery is not referenced: the contract attributes cannot be resolved.");
            return null;
        }
        if (!input.NullableEnabled)
            _diagnostics.Warning(Codes.NullableDisabled, "Nullable annotations are disabled: reference types in contracts are treated as non-nullable. Enable <Nullable>enable</Nullable>.");

        string prefix = input.PrefixOverride ?? ReadPrefixAttribute(compilation) ?? input.PackageId.ToLowerInvariant();
        if (!Naming.IsValidId(prefix))
            _diagnostics.Error(Codes.InvalidName, $"Service ID prefix '{prefix}' may contain only ASCII letters, digits, '.', '-' and '_'.");

        var services = new List<ServiceModel>();
        foreach (var type in AllTypes(compilation.Assembly.GlobalNamespace))
        {
            if (type.TypeKind != Microsoft.CodeAnalysis.TypeKind.Interface) continue;
            var native = Attribute(type, NativeServiceAttr);
            var managed = Attribute(type, ManagedServiceAttr);
            if (native is null && managed is null) continue;
            if (native is not null && managed is not null)
            {
                _diagnostics.Error(Codes.InvalidContract, $"{type.Name} cannot be both [NativeService] and [ManagedService].", Loc(type));
                continue;
            }
            var kind = native is not null ? ServiceKind.Native : ServiceKind.Managed;
            string name = (native ?? managed)!.ConstructorArguments.FirstOrDefault().Value as string ?? "";
            if (AnalyzeService(type, kind, name, prefix) is { } service) services.Add(service);
        }

        foreach (var group in services.GroupBy(s => s.Id).Where(g => g.Count() > 1))
            _diagnostics.Error(Codes.DuplicateService, $"Service ID '{group.Key}' is declared by {string.Join(", ", group.Select(s => s.InterfaceName))}.");

        var dtos = _dtos.Values.Where(d => d is not null).Cast<DtoModel>().OrderBy(d => d.Name, StringComparer.Ordinal).ToImmutableArray();
        var enums = _enums.Values.OrderBy(e => e.Name, StringComparer.Ordinal).ToImmutableArray();
        foreach (var group in dtos.Select(d => (d.Name, d.FullName)).Concat(enums.Select(e => (e.Name, e.FullName)))
                     .GroupBy(x => x.Name).Where(g => g.Count() > 1))
            _diagnostics.Error(Codes.DuplicateTypeName,
                $"Type name '{group.Key}' is used by {string.Join(", ", group.Select(x => x.FullName))}: native code has no namespaces, rename one of them.");

        return new ModuleModel(
            input.PackageId, prefix, input.ModuleNameOverride ?? Naming.ModuleName(input.PackageId), input.RootNamespace,
            services.OrderBy(s => s.Id, StringComparer.Ordinal).ToImmutableArray(), dtos, enums);
    }

    private ServiceModel? AnalyzeService(INamedTypeSymbol type, ServiceKind kind, string name, string prefix)
    {
        bool ok = true;
        if (!Naming.IsValidId(name) || name.Contains('/'))
        {
            _diagnostics.Error(Codes.InvalidName, $"Service name '{name}' of {type.Name} may contain only ASCII letters, digits, '.', '-' and '_'.", Loc(type));
            ok = false;
        }
        if (type.IsGenericType || type.AllInterfaces.Length > 0)
        {
            _diagnostics.Error(Codes.InvalidContract, $"{type.Name}: contract interfaces cannot be generic or inherit other interfaces.", Loc(type));
            ok = false;
        }
        bool serviceMainThread = Attribute(type, MainThreadAttr) is not null;

        var methods = new List<MethodModel>();
        foreach (var member in type.GetMembers())
        {
            if (member is IMethodSymbol { MethodKind: Microsoft.CodeAnalysis.MethodKind.Ordinary } m && !m.IsStatic)
            {
                if (AnalyzeMethod(type, m, kind, serviceMainThread) is { } model) methods.Add(model);
                else ok = false;
            }
            else if (member is IMethodSymbol { MethodKind: not Microsoft.CodeAnalysis.MethodKind.Ordinary }) continue; // accessors
            else
            {
                _diagnostics.Error(Codes.NonMethodMember, $"{type.Name}.{member.Name}: contracts may contain only instance methods.", Loc(member));
                ok = false;
            }
        }
        foreach (var group in methods.GroupBy(m => m.Id).Where(g => g.Count() > 1))
        {
            _diagnostics.Error(Codes.DuplicateMethod, $"{type.Name}: Method ID '{group.Key}' is used more than once (overloads are not supported).", Loc(type));
            ok = false;
        }
        if (!ok) return null;
        return new ServiceModel(kind, name, $"{prefix}/{name}", type.Name, type.ToDisplayString(),
            type.ContainingNamespace.IsGlobalNamespace ? "" : type.ContainingNamespace.ToDisplayString(),
            methods.ToImmutableArray(), type.DeclaredAccessibility == Accessibility.Public);
    }

    private MethodModel? AnalyzeMethod(INamedTypeSymbol service, IMethodSymbol method, ServiceKind kind, bool serviceMainThread)
    {
        string methodLocation = $"{service.Name}.{method.Name}";
        if (method.IsGenericMethod)
        {
            _diagnostics.Error(Codes.InvalidParameter, $"{methodLocation}: generic methods are not supported.", Loc(method));
            return null;
        }
        if (!method.IsAbstract)
        {
            _diagnostics.Error(Codes.InvalidContract, $"{methodLocation}: default interface implementations are not supported.", Loc(method));
            return null;
        }

        MethodKind methodKind;
        bool synchronous = false;
        TypeRef? resultType = null;
        var returnType = method.ReturnType as INamedTypeSymbol;
        string returnTypeDefinition = returnType?.OriginalDefinition.ToDisplayString() ?? "";
        switch (returnTypeDefinition)
        {
            case "System.Threading.Tasks.Task":
                methodKind = MethodKind.Void;
                break;
            case "System.Threading.Tasks.Task<TResult>":
                methodKind = MethodKind.Value;
                var result = returnType!.TypeArguments[0];
                resultType = kind == ServiceKind.Native && IsNativeView(result)
                    && result.NullableAnnotation != NullableAnnotation.Annotated
                    ? new TypeRef(TypeKind.NativeView)
                    : MapType(result, method, methodLocation + " (return)");
                if (resultType is null) return null;
                break;
            case "System.Collections.Generic.IAsyncEnumerable<T>":
                if (kind == ServiceKind.Managed)
                {
                    _diagnostics.Error(Codes.ManagedStream, $"{methodLocation}: [ManagedService] methods cannot return IAsyncEnumerable<T> in this version.", Loc(method));
                    return null;
                }
                methodKind = MethodKind.Stream;
                resultType = MapType(returnType!.TypeArguments[0], method, methodLocation + " (element)");
                if (resultType is null) return null;
                break;
            case "System.Threading.Tasks.ValueTask":
            case "System.Threading.Tasks.ValueTask<TResult>":
                _diagnostics.Error(Codes.SynchronousMethod,
                    $"{methodLocation}: asynchronous contract methods return Task, Task<T> or IAsyncEnumerable<T> (found {method.ReturnType.ToDisplayString()}).", Loc(method));
                return null;
            default:
                // void or a value: the native handler runs on the calling thread before the call returns.
                if (kind == ServiceKind.Managed)
                {
                    _diagnostics.Error(Codes.SynchronousMethod,
                        $"{methodLocation}: [ManagedService] methods must return Task or Task<T> (found {method.ReturnType.ToDisplayString()}). Native code reaches .NET from any thread, so only [NativeService] methods can be synchronous.", Loc(method));
                    return null;
                }
                synchronous = true;
                if (method.ReturnsVoid) { methodKind = MethodKind.Void; break; }
                methodKind = MethodKind.Value;
                resultType = MapType(method.ReturnType, method, methodLocation + " (return)");
                if (resultType is null) return null;
                break;
        }

        var parameters = ImmutableArray.CreateBuilder<ParameterModel>();
        bool hasCancellationToken = false;
        for (int parameterIndex = 0; parameterIndex < method.Parameters.Length; parameterIndex++)
        {
            var parameter = method.Parameters[parameterIndex];
            if (parameter.RefKind != RefKind.None || parameter.IsParams)
            {
                _diagnostics.Error(Codes.InvalidParameter, $"{methodLocation}: parameter '{parameter.Name}' cannot be ref, out, in or params.", Loc(parameter));
                return null;
            }
            if (parameter.Type.ToDisplayString() == "System.Threading.CancellationToken")
            {
                if (parameterIndex != method.Parameters.Length - 1 || hasCancellationToken)
                {
                    _diagnostics.Error(Codes.CancellationTokenPosition, $"{methodLocation}: CancellationToken must be the last parameter and appear once.", Loc(parameter));
                    return null;
                }
                if (synchronous)
                {
                    _diagnostics.Error(Codes.SynchronousCancellation, $"{methodLocation}: a synchronous method has finished when it returns and cannot take a CancellationToken. Return Task to make it cancellable.", Loc(parameter));
                    return null;
                }
                hasCancellationToken = true;
                continue;
            }
            var parameterType = MapType(parameter.Type, parameter, $"{methodLocation}({parameter.Name})");
            if (parameterType is null) return null;
            parameters.Add(new ParameterModel(parameter.Name, parameterType));
        }

        string id = Attribute(method, NativeMethodAttr)?.ConstructorArguments.FirstOrDefault().Value as string
                    ?? Naming.CamelCase(Naming.WithoutAsyncSuffix(method.Name));
        if (!Naming.IsValidId(id) || id.Contains('/'))
        {
            _diagnostics.Error(Codes.InvalidName, $"{methodLocation}: Method ID '{id}' may contain only ASCII letters, digits, '.', '-' and '_'.", Loc(method));
            return null;
        }
        bool mainThread = serviceMainThread || Attribute(method, MainThreadAttr) is not null;
        return new MethodModel(method.Name, id, methodKind, resultType, parameters.ToImmutable(), hasCancellationToken, mainThread, synchronous);
    }

    private static bool IsNativeView(ITypeSymbol type) =>
        type.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString() == "Bindery.NativeView";

    private TypeRef? MapType(ITypeSymbol type, ISymbol owner, string where)
    {
        bool nullable = false;
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } n)
        {
            nullable = true;
            type = n.TypeArguments[0];
        }
        else if (type.IsReferenceType && type.NullableAnnotation == NullableAnnotation.Annotated)
            nullable = true;

        if (IsNativeView(type))
        {
            _diagnostics.Error(Codes.UnsupportedType, $"{where}: NativeView is supported only as the direct non-null Task<NativeView> result of a [NativeService] method.", Loc(owner));
            return null;
        }

        TypeRef? Simple(TypeKind k) => new(k, nullable);

        switch (type.SpecialType)
        {
            case SpecialType.System_Boolean: return Simple(TypeKind.Bool);
            case SpecialType.System_String: return Simple(TypeKind.String);
            case SpecialType.System_Int32: return Simple(TypeKind.Int32);
            case SpecialType.System_Int64: return Simple(TypeKind.Int64);
            case SpecialType.System_Single: return Simple(TypeKind.Single);
            case SpecialType.System_Double: return Simple(TypeKind.Double);
            case SpecialType.System_Decimal: return Simple(TypeKind.Decimal);
            case SpecialType.System_DateTime: return Simple(TypeKind.DateTime);
        }

        if (type is IArrayTypeSymbol array)
        {
            if (array.Rank != 1) return Unsupported(type, owner, where);
            if (array.ElementType.SpecialType == SpecialType.System_Byte) return Simple(TypeKind.Bytes);
            var element = MapType(array.ElementType, owner, where);
            return element is null ? null : new TypeRef(TypeKind.List, nullable, Element: element) { CollectionShape = "Array" };
        }

        string full = type.OriginalDefinition.ToDisplayString();
        switch (full)
        {
            case "System.DateTimeOffset": return Simple(TypeKind.DateTimeOffset);
            case "System.Guid": return Simple(TypeKind.Guid);
            case "System.Collections.Generic.List<T>":
            case "System.Collections.Generic.IReadOnlyList<T>":
            {
                var element = MapType(((INamedTypeSymbol)type).TypeArguments[0], owner, where);
                return element is null ? null : new TypeRef(TypeKind.List, nullable, Element: element)
                { CollectionShape = full.Contains("IReadOnly") ? "ReadOnlyList" : "List" };
            }
            case "System.Collections.Generic.Dictionary<TKey, TValue>":
            {
                var args = ((INamedTypeSymbol)type).TypeArguments;
                if (args[0].SpecialType != SpecialType.System_String)
                {
                    _diagnostics.Error(Codes.UnsupportedType, $"{where}: dictionaries must have string keys (found {type.ToDisplayString()}).", Loc(owner));
                    return null;
                }
                var value = MapType(args[1], owner, where);
                return value is null ? null : new TypeRef(TypeKind.Dictionary, nullable, Element: value);
            }
        }

        if (type is INamedTypeSymbol named)
        {
            if (named.TypeKind == Microsoft.CodeAnalysis.TypeKind.Enum) return MapEnum(named, nullable, owner, where);
            if (named.TypeKind is Microsoft.CodeAnalysis.TypeKind.Class or Microsoft.CodeAnalysis.TypeKind.Struct
                && named.ContainingAssembly is not null
                && !named.ContainingNamespace.ToDisplayString().StartsWith("System", StringComparison.Ordinal))
                return MapDto(named, nullable, owner, where);
        }
        return Unsupported(type, owner, where);
    }

    private TypeRef? Unsupported(ITypeSymbol type, ISymbol owner, string where)
    {
        _diagnostics.Error(Codes.UnsupportedType, $"{where}: type '{type.ToDisplayString()}' is not supported by Bindery contracts (see the type table in the documentation).", Loc(owner));
        return null;
    }

    private TypeRef? MapEnum(INamedTypeSymbol e, bool nullable, ISymbol owner, string where)
    {
        if (e.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == "System.FlagsAttribute"))
        {
            _diagnostics.Error(Codes.FlagsEnum, $"{where}: [Flags] enum '{e.Name}' is not supported in this version.", Loc(owner));
            return null;
        }
        string full = e.ToDisplayString();
        if (!_enums.ContainsKey(full))
            _enums[full] = new EnumModel(e.Name, full,
                e.GetMembers().OfType<IFieldSymbol>().Where(f => f.IsConst).Select(f => f.Name).ToImmutableArray());
        return new TypeRef(TypeKind.Enum, nullable, e.Name);
    }

    private TypeRef? MapDto(INamedTypeSymbol t, bool nullable, ISymbol owner, string where)
    {
        string full = t.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat.WithGlobalNamespaceStyle(SymbolDisplayGlobalNamespaceStyle.Omitted));
        if (_inProgress.Contains(full)) return new TypeRef(TypeKind.Dto, nullable, t.Name); // recursive reference
        if (_dtos.TryGetValue(full, out var existing))
            return existing is null ? null : new TypeRef(TypeKind.Dto, nullable, t.Name); // null: already reported

        string what = $"{where}: DTO '{t.Name}'";
        if (t.IsGenericType || t.IsAbstract || t.IsStatic)
        {
            _diagnostics.Error(Codes.InvalidDto, $"{what} cannot be generic, abstract or static.", Loc(owner));
            _dtos[full] = null;
            return null;
        }
        if (t.TypeKind == Microsoft.CodeAnalysis.TypeKind.Class && t.BaseType is { SpecialType: not SpecialType.System_Object })
        {
            _diagnostics.Error(Codes.InvalidDto, $"{what} cannot inherit from '{t.BaseType.Name}' (no inheritance or polymorphism between DTOs).", Loc(t) ?? Loc(owner));
            _dtos[full] = null;
            return null;
        }

        _inProgress.Add(full);
        var props = ImmutableArray.CreateBuilder<PropertyModel>();
        var symbols = new List<IPropertySymbol>();
        bool ok = true;
        foreach (var p in t.GetMembers().OfType<IPropertySymbol>())
        {
            if (p.IsStatic || p.IsIndexer || p.DeclaredAccessibility != Accessibility.Public || p.GetMethod is null) continue;
            if (p.Name == "EqualityContract") continue;
            var type = MapType(p.Type, p, $"{t.Name}.{p.Name}");
            if (type is null) { ok = false; continue; }
            props.Add(new PropertyModel(p.Name, Naming.CamelCase(p.Name), type));
            symbols.Add(p);
        }
        _inProgress.Remove(full);
        if (!ok) { _dtos[full] = null; return null; }

        // Construction: a public constructor whose parameters match the properties, or a parameterless
        // constructor plus settable properties.
        ImmutableArray<string> ctorParams = [];
        var ctors = t.InstanceConstructors.Where(c => c.DeclaredAccessibility == Accessibility.Public).ToList();
        var matching = ctors
            .Where(c => c.Parameters.Length == symbols.Count && c.Parameters.Length > 0 &&
                        c.Parameters.All(cp => symbols.Any(s => string.Equals(s.Name, cp.Name, StringComparison.OrdinalIgnoreCase))))
            .OrderByDescending(c => c.Parameters.Length).FirstOrDefault();
        if (matching is not null)
            ctorParams = matching.Parameters.Select(cp => symbols.First(s => string.Equals(s.Name, cp.Name, StringComparison.OrdinalIgnoreCase)).Name).ToImmutableArray();
        else if (!(ctors.Any(c => c.Parameters.Length == 0) || t.IsValueType) || symbols.Any(s => s.SetMethod is null || s.SetMethod.DeclaredAccessibility != Accessibility.Public))
        {
            _diagnostics.Error(Codes.InvalidDto, $"{what} needs a public constructor whose parameters match its properties, or a parameterless constructor and settable properties.", Loc(t) ?? Loc(owner));
            _dtos[full] = null;
            return null;
        }

        _dtos[full] = new DtoModel(t.Name, full, props.ToImmutable(), ctorParams, t.IsValueType);
        return new TypeRef(TypeKind.Dto, nullable, t.Name);
    }

    private readonly HashSet<string> _inProgress = new(StringComparer.Ordinal);

    // ------------------------------------------------------------ helpers

    private static string? ReadPrefixAttribute(Compilation c) =>
        c.Assembly.GetAttributes().FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == ModuleAttr)?
            .ConstructorArguments.FirstOrDefault().Value as string;

    private static AttributeData? Attribute(ISymbol s, string name) =>
        s.GetAttributes().FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == name);

    private static Location? Loc(ISymbol s) => s.Locations.FirstOrDefault(l => l.IsInSource);

    private static IEnumerable<INamedTypeSymbol> AllTypes(INamespaceSymbol ns)
    {
        foreach (var t in ns.GetTypeMembers())
        {
            yield return t;
            foreach (var nested in t.GetTypeMembers()) yield return nested;
        }
        foreach (var child in ns.GetNamespaceMembers())
            foreach (var t in AllTypes(child)) yield return t;
    }
}
