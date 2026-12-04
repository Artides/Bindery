using System.Buffers.Binary;
using System.Xml.Linq;

namespace Bindery.Engine.Native;

public enum AppleLinkage { Dynamic, Static }

public sealed record XcframeworkSlice(string Identifier, string Platform, string? Variant, string LibraryPath, string BinaryPath)
{
    public bool IsSimulator => Variant == "simulator";
    public bool IsDevice => Platform == "ios" && Variant is null;
}

/// <summary>What Bindery needs to know about a vendor XCFramework (§6.4): slices, linkage, privacy manifest.</summary>
public sealed record XcframeworkInfo(string Path, string Name, IReadOnlyList<XcframeworkSlice> Slices, AppleLinkage Linkage, bool HasPrivacyManifest)
{
    public bool HasIosDevice => Slices.Any(s => s.IsDevice);
    public bool HasIosSimulator => Slices.Any(s => s.Platform == "ios" && s.IsSimulator);

    public static XcframeworkInfo Read(string path)
    {
        path = System.IO.Path.GetFullPath(path).TrimEnd('/');
        string plist = System.IO.Path.Combine(path, "Info.plist");
        if (!File.Exists(plist)) throw new InvalidDataException($"{path} is not an XCFramework (Info.plist not found)");

        var slices = new List<XcframeworkSlice>();
        var root = ReadPlistDictionary(XDocument.Load(plist).Root?.Element("dict"));
        if (root.GetValueOrDefault("AvailableLibraries") is not XElement libraries)
            throw new InvalidDataException($"{plist}: AvailableLibraries not found");
        foreach (var entry in libraries.Elements("dict").Select(ReadPlistDictionary))
        {
            string id = GetPlistString(entry, "LibraryIdentifier") ?? throw new InvalidDataException($"{plist}: library without LibraryIdentifier");
            string library = GetPlistString(entry, "LibraryPath") ?? throw new InvalidDataException($"{plist}: {id} has no LibraryPath");
            string binary = GetPlistString(entry, "BinaryPath")
                ?? (library.EndsWith(".framework", StringComparison.Ordinal) ? $"{library}/{System.IO.Path.GetFileNameWithoutExtension(library)}" : library);
            slices.Add(new XcframeworkSlice(id, GetPlistString(entry, "SupportedPlatform") ?? "", GetPlistString(entry, "SupportedPlatformVariant"), library, binary));
        }
        if (slices.Count == 0) throw new InvalidDataException($"{plist}: no libraries");

        var linkages = slices.Select(s => LinkageOf(System.IO.Path.Combine(path, s.Identifier, s.BinaryPath))).Distinct().ToList();
        if (linkages.Count > 1) throw new InvalidDataException($"{path} mixes static and dynamic slices");

        bool privacy = File.Exists(System.IO.Path.Combine(path, "PrivacyInfo.xcprivacy"))
            || slices.Any(s => File.Exists(System.IO.Path.Combine(path, s.Identifier, s.LibraryPath, "PrivacyInfo.xcprivacy")));
        return new XcframeworkInfo(path, System.IO.Path.GetFileNameWithoutExtension(path), slices, linkages[0], privacy);
    }

    /// <summary>Static archives start with <c>!&lt;arch&gt;</c>; dynamic libraries are Mach-O MH_DYLIB (fat or thin).</summary>
    internal static AppleLinkage LinkageOf(string binary)
    {
        if (!File.Exists(binary)) throw new InvalidDataException($"binary not found: {binary}");
        using var binaryStream = File.OpenRead(binary);
        Span<byte> binaryHeader = stackalloc byte[32];
        if (binaryStream.Read(binaryHeader) < 16) throw new InvalidDataException($"{binary} is too short");
        if (binaryHeader[..8].SequenceEqual("!<arch>\n"u8)) return AppleLinkage.Static;

        uint magic = BinaryPrimitives.ReadUInt32BigEndian(binaryHeader);
        if (magic is 0xCAFEBABE or 0xCAFEBABF) // fat: read the first architecture
        {
            bool fat64 = magic == 0xCAFEBABF;
            long sliceOffsetBytes = fat64 ? (long)BinaryPrimitives.ReadUInt64BigEndian(binaryHeader[16..]) : BinaryPrimitives.ReadUInt32BigEndian(binaryHeader[16..]);
            binaryStream.Position = sliceOffsetBytes;
            if (binaryStream.Read(binaryHeader) < 16) throw new InvalidDataException($"{binary}: truncated fat binary");
            if (binaryHeader[..8].SequenceEqual("!<arch>\n"u8)) return AppleLinkage.Static;
        }
        uint thinMagic = BinaryPrimitives.ReadUInt32LittleEndian(binaryHeader);
        if (thinMagic is not (0xFEEDFACF or 0xFEEDFACE)) throw new InvalidDataException($"{binary} is neither a Mach-O file nor a static archive");
        uint fileType = BinaryPrimitives.ReadUInt32LittleEndian(binaryHeader[12..]);
        return fileType switch
        {
            6 => AppleLinkage.Dynamic,          // MH_DYLIB
            1 => AppleLinkage.Static,           // MH_OBJECT (relocatable object used as a static framework)
            _ => throw new InvalidDataException($"{binary}: unsupported Mach-O file type {fileType}"),
        };
    }

    private static Dictionary<string, XElement> ReadPlistDictionary(XElement? dict)
    {
        var result = new Dictionary<string, XElement>(StringComparer.Ordinal);
        if (dict is null) return result;
        var nodes = dict.Elements().ToList();
        for (int i = 0; i + 1 < nodes.Count; i += 2)
            if (nodes[i].Name == "key") result[nodes[i].Value] = nodes[i + 1];
        return result;
    }

    private static string? GetPlistString(Dictionary<string, XElement> entries, string key) => entries.TryGetValue(key, out var valueElement) ? valueElement.Value : null;
}
