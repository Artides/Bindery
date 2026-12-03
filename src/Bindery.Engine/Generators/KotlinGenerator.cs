using Bindery.Engine.Model;

namespace Bindery.Engine.Generators;

/// <summary>Generates the Kotlin side (M4).</summary>
public sealed class KotlinGenerator(ModuleModel module)
{
    public static string PackageName(ModuleModel m) => "dev.bindery.generated." + m.ModuleName.ToLowerInvariant();

    /// <summary>JNI name of the generated registration class.</summary>
    public static string RegistrationClass(ModuleModel m) => PackageName(m).Replace('.', '/') + "/BinderyRegistration";

    public IReadOnlyDictionary<string, string> Generate() => new Dictionary<string, string>();

    public ModuleModel Module => module;
}
