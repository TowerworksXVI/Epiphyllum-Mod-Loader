using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace EpiphyllumModLoader.Core.Migoto;

/// <summary>
/// The <c>d3dx.ini</c> this app ships, kept inside the app as well as beside the loader, and the rule for
/// combining it with the ini a 3DMigoto package brings. The copy beside the loader is the user's to edit, so
/// it can't serve as the source when the host is rebuilt; this one can.
///
/// <para>A package's ini is used only when it configures this DLL. A release that also holds a build for
/// another graphics API may bring that build's ini, which says so in its <c>[Loader]</c> section's
/// <c>module</c> key; its sections mean nothing to <c>d3d11.dll</c>, so this app's ini is installed alone.</para>
///
/// <para>A package's ini is the fork's own defaults for keys this app has no opinion on. Layering keeps the
/// package's file and replaces, whole, every section this app's ini defines: the loader target, the include
/// rules, the reload keys, the texture hook, the mods toggle and the overlay window. A section of ours the
/// package doesn't have is added at the end. Whole sections, not keys, because a section's meaning is its
/// keys together: the package's <c>[Loader]</c> names another loader and another DLL, and one of its keys
/// left behind would point the host at them.</para>
///
/// <para>The text is handled as bytes mapped one to one onto characters, so a comment in an encoding this
/// app didn't expect comes out byte for byte as it went in.</para>
/// </summary>
public static class HostTemplate
{
    private const string ResourceName = "EpiphyllumModLoader.Core.Migoto.d3dx.ini";

    private static readonly Encoding Raw = Encoding.Latin1;

    /// <summary>This app's own ini, as shipped.</summary>
    public static byte[] OwnIni()
    {
        using var stream = typeof(HostTemplate).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"The {ResourceName} resource is missing from the build.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    /// <summary>The ini to install: this app's own when the package brought none or brought one for another
    /// DLL, else the package's with this app's sections over it. Either way <paramref name="settings"/>'
    /// keys are written in.</summary>
    /// <param name="packageIni">The package's <c>d3dx.ini</c>, or null.</param>
    /// <param name="packageName">The package's file name, for the note at the top of a layered ini.</param>
    public static byte[] Build(byte[]? packageIni, string packageName, HostSettings settings)
    {
        string ours = Raw.GetString(StripBom(OwnIni(), out _));
        if (packageIni is null) return Raw.GetBytes(settings.ApplyTo(ours));

        byte[] theirs = StripBom(Utf16ToUtf8(packageIni), out bool bom);
        if (!Configures(Raw.GetString(theirs), MigotoDll.FileName)) return Raw.GetBytes(settings.ApplyTo(ours));
        string layered = Layer(Raw.GetString(theirs), ours, Raw.GetString(Encoding.UTF8.GetBytes(packageName)));
        byte[] body = Raw.GetBytes(settings.ApplyTo(layered));
        return bom ? [.. Encoding.UTF8.Preamble, .. body] : body;
    }

    /// <summary>The names of the sections this app's ini defines, in file order.</summary>
    public static IReadOnlyList<string> OwnSections() =>
        Blocks(Raw.GetString(StripBom(OwnIni(), out _))).Where(b => b.Name is not null).Select(b => b.Name!).ToList();

    /// <summary><paramref name="theirs"/> with every section <paramref name="ours"/> defines replaced by
    /// ours, in the position of the package's first section of that name; later ones of the name are dropped,
    /// since 3DMigoto would merge them back in. Sections only ours has follow at the end. The comment lines
    /// directly above a section header belong to it and travel with it. Line endings follow the package.</summary>
    internal static string Layer(string theirs, string ours, string packageName)
    {
        string nl = theirs.Contains("\r\n") ? "\r\n" : "\n";
        var own = Blocks(ours).Where(b => b.Name is not null).ToList();
        var byName = new Dictionary<string, Block>(StringComparer.OrdinalIgnoreCase);
        foreach (var block in own) byName.TryAdd(block.Name!, block);

        var lines = new List<string>
        {
            $"; Epiphyllum Mod Loader built this file from the d3dx.ini in {packageName}.",
            "; These sections are Epiphyllum Mod Loader's own and replace the package's:",
            "; " + string.Join(", ", own.Select(b => b.Name)),
            "",
        };
        var placed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var block in Blocks(theirs))
        {
            if (block.Name is null || !byName.TryGetValue(block.Name, out var mine)) lines.AddRange(block.Lines);
            else if (placed.Add(block.Name)) Place(lines, mine);
        }
        foreach (var block in own)
            if (placed.Add(block.Name!)) Place(lines, block);

        while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        return string.Join(nl, lines) + nl;
    }

    /// <summary>Whether an ini is written for <paramref name="dll"/>: its <c>[Loader]</c> section names that
    /// DLL as the module to load, or names none.</summary>
    internal static bool Configures(string ini, string dll)
    {
        foreach (var block in Blocks(ini))
        {
            if (!string.Equals(block.Name, "Loader", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (string raw in block.Lines)
            {
                string line = raw.Trim();
                int equals = line.IndexOf('=');
                if (equals < 1 || line[0] == ';') continue;
                if (!string.Equals(line[..equals].Trim(), "module", StringComparison.OrdinalIgnoreCase)) continue;
                string value = line[(equals + 1)..].Trim().Trim('"');
                int slash = value.LastIndexOfAny(['\\', '/']);
                if (!string.Equals(value[(slash + 1)..], dll, StringComparison.OrdinalIgnoreCase)) return false;
            }
        }
        return true;
    }

    /// <summary>Add one of our sections, set off by a blank line on each side.</summary>
    private static void Place(List<string> lines, Block block)
    {
        if (lines.Count > 0 && lines[^1].Trim().Length > 0) lines.Add("");
        int end = block.Lines.Count;
        while (end > 0 && block.Lines[end - 1].Trim().Length == 0) end--;
        lines.AddRange(block.Lines.Take(end));
        lines.Add("");
    }

    /// <summary>One section of an ini: the comment lines directly above its header, the header, and every
    /// line down to the next section's comments. <see cref="Name"/> is null for the lines before the first
    /// section.</summary>
    private sealed record Block(string? Name, List<string> Lines);

    private static List<Block> Blocks(string text)
    {
        var blocks = new List<Block>();
        var current = new Block(null, new List<string>());
        blocks.Add(current);
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (SectionName(line) is not { } name)
            {
                current.Lines.Add(line);
                continue;
            }
            // the comment lines directly above the header leave the block before it
            int first = current.Lines.Count;
            while (first > 0 && current.Lines[first - 1].TrimStart().StartsWith(';')) first--;
            var lines = current.Lines.GetRange(first, current.Lines.Count - first);
            current.Lines.RemoveRange(first, current.Lines.Count - first);
            lines.Add(line);
            current = new Block(name, lines);
            blocks.Add(current);
        }
        // a file ending in a newline splits into one empty last line, which is not content
        if (current.Lines.Count > 0 && current.Lines[^1].Length == 0) current.Lines.RemoveAt(current.Lines.Count - 1);
        return blocks;
    }

    private static string? SectionName(string raw)
    {
        string line = raw.Trim();
        if (line.Length < 2 || line[0] != '[') return null;
        int close = line.IndexOf(']');
        return close < 1 ? null : line[1..close].Trim();
    }

    private static byte[] StripBom(byte[] data, out bool hadBom)
    {
        hadBom = data.AsSpan().StartsWith(Encoding.UTF8.Preamble);
        return hadBom ? data[3..] : data;
    }

    /// <summary>A UTF-16 file, told by its byte-order mark, as UTF-8; any other file unchanged.</summary>
    private static byte[] Utf16ToUtf8(byte[] data)
    {
        if (data.Length < 2) return data;
        Encoding? utf16 = (data[0], data[1]) switch
        {
            (0xFF, 0xFE) => Encoding.Unicode,
            (0xFE, 0xFF) => Encoding.BigEndianUnicode,
            _ => null,
        };
        return utf16 is null ? data : Encoding.UTF8.GetBytes(utf16.GetString(data, 2, data.Length - 2));
    }
}
