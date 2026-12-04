using System.Text;

namespace Bindery.Engine.Util;

/// <summary>Indented text writer for generated sources.</summary>
public sealed class CodeWriter(string indentUnit = "    ")
{
    private readonly StringBuilder _text = new();
    private int _indentLevel;

    public CodeWriter Line(string text = "")
    {
        if (text.Length == 0) { _text.Append('\n'); return this; }
        for (int i = 0; i < _indentLevel; i++) _text.Append(indentUnit);
        _text.Append(text).Append('\n');
        return this;
    }

    public CodeWriter Open(string text)
    {
        Line(text + " {");
        _indentLevel++;
        return this;
    }

    public CodeWriter Close(string suffix = "")
    {
        _indentLevel--;
        return Line("}" + suffix);
    }

    public CodeWriter Indent() { _indentLevel++; return this; }
    public CodeWriter Outdent() { _indentLevel--; return this; }

    public override string ToString() => _text.ToString();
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

    /// <summary>Records stale files in <see cref="Deleted"/> without removing them in a dry run.</summary>
    public void DeleteStaleGeneratedFiles(string directory, IEnumerable<string> retainedPaths, string searchPattern = "*")
    {
        if (!Directory.Exists(directory)) return;
        var retainedFullPaths = new HashSet<string>(retainedPaths.Select(Path.GetFullPath), StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(directory, searchPattern, SearchOption.AllDirectories))
        {
            if (retainedFullPaths.Contains(Path.GetFullPath(file))) continue;
            Deleted.Add(file);
            if (!DryRun) File.Delete(file);
        }
    }
}
