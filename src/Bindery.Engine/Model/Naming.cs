using System.Text;

namespace Bindery.Engine.Model;

public static class Naming
{
    public static string WithoutInterfacePrefix(string name) =>
        name.Length > 1 && name[0] == 'I' && char.IsUpper(name[1]) ? name[1..] : name;

    public static string WithoutAsyncSuffix(string name) =>
        name.EndsWith("Async", StringComparison.Ordinal) && name.Length > 5 ? name[..^5] : name;

    /// <summary><c>PayAsync</c> → <c>pay</c>; <c>URLValue</c> → <c>urlValue</c>.</summary>
    public static string CamelCase(string name)
    {
        if (string.IsNullOrEmpty(name) || char.IsLower(name[0])) return name;
        var chars = name.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            bool nextIsLower = i + 1 < chars.Length && char.IsLower(chars[i + 1]);
            if (i > 0 && nextIsLower) break;
            chars[i] = char.ToLowerInvariant(chars[i]);
        }
        return new string(chars);
    }

    public static string PascalCase(string name) =>
        string.IsNullOrEmpty(name) ? name : char.ToUpperInvariant(name[0]) + name[1..];

    /// <summary><c>Contoso.Payments</c> → <c>ContosoPayments</c> (Swift module, framework, Gradle module).</summary>
    public static string ModuleName(string packageId)
    {
        var moduleName = new StringBuilder();
        bool upper = true;
        foreach (char c in packageId)
        {
            if (char.IsLetterOrDigit(c))
            {
                moduleName.Append(upper ? char.ToUpperInvariant(c) : c);
                upper = false;
            }
            else upper = true;
        }
        if (moduleName.Length == 0 || char.IsDigit(moduleName[0])) moduleName.Insert(0, 'M');
        return moduleName.ToString();
    }

    public static bool IsValidId(string id) =>
        id.Length > 0 && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' or '/');

    private static readonly HashSet<string> SwiftKeywords =
    [
        "associatedtype", "class", "deinit", "enum", "extension", "fileprivate", "func", "import", "init", "inout",
        "internal", "let", "open", "operator", "private", "precedencegroup", "protocol", "public", "rethrows",
        "static", "struct", "subscript", "typealias", "var", "break", "case", "catch", "continue", "default", "defer",
        "do", "else", "fallthrough", "for", "guard", "if", "in", "repeat", "return", "throw", "switch", "where",
        "while", "Any", "as", "await", "false", "is", "nil", "self", "Self", "super", "throws", "true", "try", "Type",
    ];

    public static string SwiftIdentifier(string name) => SwiftKeywords.Contains(name) ? $"`{name}`" : name;

    private static readonly HashSet<string> KotlinKeywords =
    [
        "as", "break", "class", "continue", "do", "else", "false", "for", "fun", "if", "in", "interface", "is",
        "null", "object", "package", "return", "super", "this", "throw", "true", "try", "typealias", "typeof",
        "val", "var", "when", "while",
    ];

    public static string KotlinIdentifier(string name) => KotlinKeywords.Contains(name) ? $"`{name}`" : name;

    private static readonly HashSet<string> CSharpKeywords =
    [
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const",
        "continue", "decimal", "default", "delegate", "do", "double", "else", "enum", "event", "explicit", "extern",
        "false", "finally", "fixed", "float", "for", "foreach", "goto", "if", "implicit", "in", "int", "interface",
        "internal", "is", "lock", "long", "namespace", "new", "null", "object", "operator", "out", "override",
        "params", "private", "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short",
        "sizeof", "stackalloc", "static", "string", "struct", "switch", "this", "throw", "true", "try", "typeof",
        "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "virtual", "void", "volatile", "while",
    ];

    public static string CSharpIdentifier(string name) => CSharpKeywords.Contains(name) ? "@" + name : name;
}
