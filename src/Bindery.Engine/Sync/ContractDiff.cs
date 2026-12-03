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

        var oldServices = before.Services.ToDictionary(s => s.Id);
        var newServices = after.Services.ToDictionary(s => s.Id);
        foreach (var s in after.Services.Where(s => !oldServices.ContainsKey(s.Id)))
            changes.Add(new(ChangeKind.Added, $"service {s.Id}", $"{s.InterfaceName} ({Kind(s)}), {s.Methods.Length} methods", Breaking: false, NativeHandler(s)));
        foreach (var s in before.Services.Where(s => !newServices.ContainsKey(s.Id)))
            changes.Add(new(ChangeKind.Removed, $"service {s.Id}", s.InterfaceName, Breaking: true));
        foreach (var s in after.Services.Where(s => oldServices.ContainsKey(s.Id)))
            CompareService(oldServices[s.Id], s, changes);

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
        var oldMethods = before.Methods.ToDictionary(m => m.Id);
        var newMethods = after.Methods.ToDictionary(m => m.Id);
        foreach (var m in after.Methods.Where(m => !oldMethods.ContainsKey(m.Id)))
            changes.Add(new(ChangeKind.Added, $"method {after.Id}.{m.Id}", Signature(m),
                // A new .NET → native method is safe for old peers only if nobody calls it; a new
                // managed method is called by native code built against the new contract only.
                Breaking: false, handler));
        foreach (var m in before.Methods.Where(m => !newMethods.ContainsKey(m.Id)))
            changes.Add(new(ChangeKind.Removed, $"method {after.Id}.{m.Id}", Signature(m), Breaking: true, handler));
        foreach (var m in after.Methods.Where(m => oldMethods.ContainsKey(m.Id)))
        {
            var o = oldMethods[m.Id];
            string oldSig = Signature(o), newSig = Signature(m);
            if (oldSig != newSig)
                changes.Add(new(ChangeKind.Changed, $"method {after.Id}.{m.Id}", $"{oldSig} → {newSig}", Breaking: WireChanged(o, m), handler));
            else if (o.MainThread != m.MainThread)
                changes.Add(new(ChangeKind.Changed, $"method {after.Id}.{m.Id}", m.MainThread ? "now [MainThread]" : "no longer [MainThread]", Breaking: false, handler));
            else if (o.CSharpName != m.CSharpName)
                changes.Add(new(ChangeKind.Changed, $"method {after.Id}.{m.Id}", $"C# name {o.CSharpName} → {m.CSharpName}", Breaking: true));
        }
    }

    /// <summary>The cancellation token does not travel; everything else in the signature is on the wire.</summary>
    private static bool WireChanged(MethodModel a, MethodModel b) =>
        a.Kind != b.Kind || !Equals(a.Result, b.Result) || !a.Parameters.SequenceEqual(b.Parameters);

    private static void CompareDtos(ModuleModel before, ModuleModel after, List<ContractChange> changes)
    {
        var old = before.Dtos.ToDictionary(d => d.Name);
        var current = after.Dtos.ToDictionary(d => d.Name);
        foreach (var d in after.Dtos.Where(d => !old.ContainsKey(d.Name)))
            changes.Add(new(ChangeKind.Added, $"dto {d.Name}", $"{d.Properties.Length} properties", Breaking: false));
        foreach (var d in before.Dtos.Where(d => !current.ContainsKey(d.Name)))
            changes.Add(new(ChangeKind.Removed, $"dto {d.Name}", "no longer used by any contract", Breaking: false));
        foreach (var d in after.Dtos.Where(d => old.ContainsKey(d.Name)))
        {
            var oldProps = old[d.Name].Properties.ToDictionary(p => p.JsonName);
            var newProps = d.Properties.ToDictionary(p => p.JsonName);
            foreach (var p in d.Properties.Where(p => !oldProps.ContainsKey(p.JsonName)))
                // Old peers do not send it: fine only if the new side accepts it missing.
                changes.Add(new(ChangeKind.Added, $"property {d.Name}.{p.JsonName}", p.Type.ToString(), Breaking: !p.Type.Nullable));
            foreach (var p in old[d.Name].Properties.Where(p => !newProps.ContainsKey(p.JsonName)))
                // Old peers still expect it: fine only if they accepted it missing.
                changes.Add(new(ChangeKind.Removed, $"property {d.Name}.{p.JsonName}", p.Type.ToString(), Breaking: !p.Type.Nullable));
            foreach (var p in d.Properties.Where(p => oldProps.ContainsKey(p.JsonName)))
            {
                var o = oldProps[p.JsonName];
                if (Equals(o.Type, p.Type)) continue;
                // Even a nullability change breaks one direction: a DTO may travel both ways, and an old
                // peer either cannot read the new null or still sends a null the new side rejects.
                changes.Add(new(ChangeKind.Changed, $"property {d.Name}.{p.JsonName}", $"{o.Type} → {p.Type}", Breaking: true));
            }
        }
    }

    private static void CompareEnums(ModuleModel before, ModuleModel after, List<ContractChange> changes)
    {
        var old = before.Enums.ToDictionary(e => e.Name);
        foreach (var e in after.Enums)
        {
            if (!old.TryGetValue(e.Name, out var o))
            {
                changes.Add(new(ChangeKind.Added, $"enum {e.Name}", string.Join(", ", e.Members), Breaking: false));
                continue;
            }
            foreach (var m in e.Members.Except(o.Members))
                // An old peer receiving the new member fails to decode it.
                changes.Add(new(ChangeKind.Added, $"enum member {e.Name}.{m}", "old peers reject the new value", Breaking: true));
            foreach (var m in o.Members.Except(e.Members))
                changes.Add(new(ChangeKind.Removed, $"enum member {e.Name}.{m}", "", Breaking: true));
        }
        foreach (var e in before.Enums.Where(e => after.Enums.All(n => n.Name != e.Name)))
            changes.Add(new(ChangeKind.Removed, $"enum {e.Name}", "no longer used by any contract", Breaking: false));
    }

    public static string Signature(MethodModel m)
    {
        string args = string.Join(", ", m.Parameters.Select(p => $"{p.Name}: {p.Type}"));
        string result = m.Kind switch
        {
            MethodKind.Void => "Void",
            MethodKind.Stream => $"stream {m.Result}",
            _ => m.Result!.ToString(),
        };
        return $"{m.Id}({args}) -> {result}";
    }

    private static string Kind(ServiceModel s) => s.Kind == ServiceKind.Native ? "native" : "managed";
    private static ServiceModel? NativeHandler(ServiceModel s) => s.Kind == ServiceKind.Native ? s : null;
}
