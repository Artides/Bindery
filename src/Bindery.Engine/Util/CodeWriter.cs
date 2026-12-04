using System.Text;

namespace Bindery.Engine.Util;

/// <summary>Indented text writer for generated sources.</summary>
public sealed class CodeWriter(string indentUnit = "    ")
{
    private readonly StringBuilder _sb = new();
    private int _indent;

    public CodeWriter Line(string text = "")
    {
        if (text.Length == 0) { _sb.Append('\n'); return this; }
        for (int i = 0; i < _indent; i++) _sb.Append(indentUnit);
        _sb.Append(text).Append('\n');
        return this;
    }

    public CodeWriter Open(string text)
    {
        Line(text + " {");
        _indent++;
        return this;
    }

    public CodeWriter Close(string suffix = "")
    {
        _indent--;
        return Line("}" + suffix);
    }

    public CodeWriter Indent() { _indent++; return this; }
    public CodeWriter Outdent() { _indent--; return this; }

    public override string ToString() => _sb.ToString();
}

/// <summary>Writes generated files only when their content changes, so incremental builds stay incremental.</summary>
public sealed class OutputWriter
{
    public bool DryRun { get; init; }
    public List<string> Written { get; } = [];
    public List<string> Unchanged { get; } = [];
    public List<string> Deleted { get; } = [];

    public void Write(string path, string content)
    {
        content = content.Replace("\r\n", "\n");
        if (File.Exists(path) && File.ReadAllText(path) == content) { Unchanged.Add(path); return; }
        Written.Add(path);
        if (DryRun) return;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, new UTF8Encoding(false));
    }

    /// <summary>Binary counterpart of <see cref="Write"/>.</summary>
    public void WriteBytes(string path, byte[] content)
    {
        if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(content)) { Unchanged.Add(path); return; }
        Written.Add(path);
        if (DryRun) return;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
    }

    /// <summary>Creates a user file only if it does not exist. User files are never modified (§6.1).</summary>
    public bool CreateIfMissing(string path, string content)
    {
        if (File.Exists(path)) return false;
        Write(path, content);
        return true;
    }

    /// <summary>Removes files in a generated directory that this run did not produce.</summary>
    public void Prune(string directory, IEnumerable<string> keep, string pattern = "*")
    {
        if (!Directory.Exists(directory)) return;
        var keepSet = new HashSet<string>(keep.Select(Path.GetFullPath), StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(directory, pattern, SearchOption.AllDirectories))
        {
            if (keepSet.Contains(Path.GetFullPath(file))) continue;
            Deleted.Add(file);
            if (!DryRun) File.Delete(file);
        }
    }
}
