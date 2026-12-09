using Bindery.Engine.Model;

namespace Bindery.Engine.Sync;

public enum ChangeKind { Added, Removed, Changed }

/// <param name="Subject">e.g. <c>method contoso.greeter/greeter.add</c>.</param>
/// <param name="Breaking">Existing consumers or native peers built from the old contract stop working.</param>
/// <param name="Handler">Native service whose handler must be updated, if any.</param>
public sealed record ContractChange(ChangeKind Kind, string Subject, string Detail, bool Breaking, ServiceModel? Handler = null)
{
    public override string ToString() => $"{Kind switch { ChangeKind.Added => "+", ChangeKind.Removed => "-", _ => "~" }} {Subject}: {Detail}{(Breaking ? "  [breaking]" : "")}";
}

/// <summary>
/// Compares two IRs (§M3 sync): services, methods, DTOs and enums added, removed or changed. A change is
/// breaking when a consumer or native peer built from the old contract can no longer talk to the new one.
/// </summary>
public static class ContractDiff
{
    public static IReadOnlyList<ContractChange> Compare(ModuleModel before, ModuleModel after)
    {
        var changes = new List<ContractChange>();
        if (before.Prefix != after.Prefix)
            changes.Add(new(ChangeKind.Changed, "module", $"Service ID prefix '{before.Prefix}' → '{after.Prefix}'", Breaking: true));

        var previousServicesById = before.Services.ToDictionary(service => service.Id);
        var currentServicesById = after.Services.ToDictionary(service => service.Id);
        foreach (var service in after.Services.Where(service => !previousServicesById.ContainsKey(service.Id)))
            changes.Add(new(ChangeKind.Added, $"service {service.Id}", $"{service.InterfaceName} ({Kind(service)}), {service.Methods.Length} methods", Breaking: false, NativeHandler(service)));
        foreach (var service in before.Services.Where(service => !currentServicesById.ContainsKey(service.Id)))
            changes.Add(new(ChangeKind.Removed, $"service {service.Id}", service.InterfaceName, Breaking: true));
        foreach (var service in after.Services.Where(service => previousServicesById.ContainsKey(service.Id)))
            CompareService(previousServicesById[service.Id], service, changes);

        CompareDtos(before, after, changes);
        CompareEnums(before, after, changes);
        return changes;
    }

    private static void CompareService(ServiceModel before, ServiceModel after, List<ContractChange> changes)
    {
        if (before.Kind != after.Kind)
        {
            changes.Add(new(ChangeKind.Changed, $"service {after.Id}", $"{Kind(before)} → {Kind(after)}", Breaking: true, NativeHandler(after)));
            return;
        }
        var handler = NativeHandler(after);
        var previousMethodsById = before.Methods.ToDictionary(method => method.Id);
        var currentMethodsById = after.Methods.ToDictionary(method => method.Id);
        foreach (var method in after.Methods.Where(method => !previousMethodsById.ContainsKey(method.Id)))
            changes.Add(new(ChangeKind.Added, $"method {after.Id}.{method.Id}", FormatMethodSignature(method),
                // A new .NET → native method is safe for old peers only if nobody calls it; a new
                // managed method is called by native code built against the new contract only.
                Breaking: false, handler));
        foreach (var method in before.Methods.Where(method => !currentMethodsById.ContainsKey(method.Id)))
            changes.Add(new(ChangeKind.Removed, $"method {after.Id}.{method.Id}", FormatMethodSignature(method), Breaking: true, handler));
        foreach (var method in after.Methods.Where(method => previousMethodsById.ContainsKey(method.Id)))
        {
            var previousMethod = previousMethodsById[method.Id];
            string previousSignature = FormatMethodSignature(previousMethod), currentSignature = FormatMethodSignature(method);
            if (previousSignature != currentSignature)
                changes.Add(new(ChangeKind.Changed, $"method {after.Id}.{method.Id}", $"{previousSignature} → {currentSignature}", Breaking: HasWireSignatureChanged(previousMethod, method), handler));
            else if (previousMethod.MainThread != method.MainThread)
                changes.Add(new(ChangeKind.Changed, $"method {after.Id}.{method.Id}", method.MainThread ? "now [MainThread]" : "no longer [MainThread]", Breaking: false, handler));
            else if (previousMethod.CSharpName != method.CSharpName)
                changes.Add(new(ChangeKind.Changed, $"method {after.Id}.{method.Id}", $"C# name {previousMethod.CSharpName} → {method.CSharpName}", Breaking: true));
        }
    }

    /// <summary>The cancellation token is local to each peer.</summary>
    private static bool HasWireSignatureChanged(MethodModel before, MethodModel after) =>
        before.Kind != after.Kind || before.Synchronous != after.Synchronous || !Equals(before.Result, after.Result) || !before.Parameters.SequenceEqual(after.Parameters);

    private static void CompareDtos(ModuleModel before, ModuleModel after, List<ContractChange> changes)
    {
        var previousDtosByName = before.Dtos.ToDictionary(dto => dto.Name);
        var currentDtosByName = after.Dtos.ToDictionary(dto => dto.Name);
        foreach (var dto in after.Dtos.Where(dto => !previousDtosByName.ContainsKey(dto.Name)))
            changes.Add(new(ChangeKind.Added, $"dto {dto.Name}", $"{dto.Properties.Length} properties", Breaking: false));
        foreach (var dto in before.Dtos.Where(dto => !currentDtosByName.ContainsKey(dto.Name)))
            changes.Add(new(ChangeKind.Removed, $"dto {dto.Name}", "no longer used by any contract", Breaking: false));
        foreach (var dto in after.Dtos.Where(dto => previousDtosByName.ContainsKey(dto.Name)))
        {
            var previousPropertiesByJsonName = previousDtosByName[dto.Name].Properties.ToDictionary(property => property.JsonName);
            var currentPropertiesByJsonName = dto.Properties.ToDictionary(property => property.JsonName);
            foreach (var property in dto.Properties.Where(property => !previousPropertiesByJsonName.ContainsKey(property.JsonName)))
                // Old peers do not send it: fine only if the new side accepts it missing.
                changes.Add(new(ChangeKind.Added, $"property {dto.Name}.{property.JsonName}", property.Type.ToString(), Breaking: !property.Type.Nullable));
            foreach (var property in previousDtosByName[dto.Name].Properties.Where(property => !currentPropertiesByJsonName.ContainsKey(property.JsonName)))
                // Old peers still expect it: fine only if they accepted it missing.
                changes.Add(new(ChangeKind.Removed, $"property {dto.Name}.{property.JsonName}", property.Type.ToString(), Breaking: !property.Type.Nullable));
            foreach (var property in dto.Properties.Where(property => previousPropertiesByJsonName.ContainsKey(property.JsonName)))
            {
                var previousProperty = previousPropertiesByJsonName[property.JsonName];
                if (Equals(previousProperty.Type, property.Type)) continue;
                // Even a nullability change breaks one direction: a DTO may travel both ways, and an old
                // peer either cannot read the new null or still sends a null the new side rejects.
                changes.Add(new(ChangeKind.Changed, $"property {dto.Name}.{property.JsonName}", $"{previousProperty.Type} → {property.Type}", Breaking: true));
            }
        }
    }

    private static void CompareEnums(ModuleModel before, ModuleModel after, List<ContractChange> changes)
    {
        var previousEnumsByName = before.Enums.ToDictionary(enumModel => enumModel.Name);
        foreach (var enumModel in after.Enums)
        {
            if (!previousEnumsByName.TryGetValue(enumModel.Name, out var previousEnum))
            {
                changes.Add(new(ChangeKind.Added, $"enum {enumModel.Name}", string.Join(", ", enumModel.Members), Breaking: false));
                continue;
            }
            foreach (var member in enumModel.Members.Except(previousEnum.Members))
                changes.Add(new(ChangeKind.Added, $"enum member {enumModel.Name}.{member}", "old peers reject the new value", Breaking: true));
            foreach (var member in previousEnum.Members.Except(enumModel.Members))
                changes.Add(new(ChangeKind.Removed, $"enum member {enumModel.Name}.{member}", "", Breaking: true));
        }
        foreach (var enumModel in before.Enums.Where(enumModel => after.Enums.All(currentEnum => currentEnum.Name != enumModel.Name)))
            changes.Add(new(ChangeKind.Removed, $"enum {enumModel.Name}", "no longer used by any contract", Breaking: false));
    }

    public static string FormatMethodSignature(MethodModel method)
    {
        string parameters = string.Join(", ", method.Parameters.Select(parameter => $"{parameter.Name}: {parameter.Type}"));
        string result = method.Kind switch
        {
            MethodKind.Void => "Void",
            MethodKind.Stream => $"stream {method.Result}",
            _ => method.Result!.ToString(),
        };
        return $"{method.Id}({parameters}) -> {result}";
    }

    private static string Kind(ServiceModel s) => s.Kind == ServiceKind.Native ? "native" : "managed";
    private static ServiceModel? NativeHandler(ServiceModel s) => s.Kind == ServiceKind.Native ? s : null;
}
