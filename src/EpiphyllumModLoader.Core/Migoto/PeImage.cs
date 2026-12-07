using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace EpiphyllumModLoader.Core.Migoto;

/// <summary>
/// The facts this app reads out of a Windows DLL's own headers: whether it is 64-bit, the names it
/// exports, and the DLLs it imports from, delay-loaded ones included. Read from the bytes, without loading
/// the file, so a DLL nobody has vetted is never run to be looked at.
/// </summary>
internal sealed record PeImage(bool IsX64, IReadOnlySet<string> Exports, IReadOnlyList<string> Imports)
{
    /// <summary>More import entries than any real DLL has; a table that runs past it is not read further.</summary>
    private const int MaxImports = 4096;

    private const ushort MachineAmd64 = 0x8664;
    private const ushort MagicPe32Plus = 0x20b;

    /// <summary>The image's facts, or null when the bytes aren't a readable PE file. Every offset is checked
    /// against the file's length, so a truncated or crafted file reads as "not a DLL", never as a crash.</summary>
    public static PeImage? Read(ReadOnlySpan<byte> data)
    {
        try { return Parse(data); }
        catch (Exception e) when (e is ArgumentOutOfRangeException or IndexOutOfRangeException or OverflowException)
        {
            return null;
        }
    }

    private static PeImage? Parse(ReadOnlySpan<byte> d)
    {
        if (d.Length < 0x40 || d[0] != 'M' || d[1] != 'Z') return null;
        int pe = checked((int)U32(d, 0x3c));
        if (U32(d, pe) != 0x00004550) return null;   // "PE\0\0"
        ushort machine = U16(d, pe + 4);
        int sectionCount = U16(d, pe + 6);
        int optionalSize = U16(d, pe + 20);
        int optional = pe + 24;
        bool plus = U16(d, optional) == MagicPe32Plus;

        // The data directories follow the optional header's fixed part: exports first, imports second,
        // delay-loaded imports fourteenth. The count before them says how many the file has.
        int directories = optional + (plus ? 112 : 96);
        uint directoryCount = U32(d, directories - 4);
        uint exportRva = directoryCount > 0 ? U32(d, directories) : 0;
        var sections = new List<(uint Va, uint Size, uint Raw)>();
        int table = optional + optionalSize;
        for (int i = 0; i < sectionCount; i++)
        {
            int s = table + i * 40;
            sections.Add((U32(d, s + 12), Math.Max(U32(d, s + 8), U32(d, s + 16)), U32(d, s + 20)));
        }

        var exports = new HashSet<string>(StringComparer.Ordinal);
        if (exportRva != 0 && Offset(sections, exportRva) is { } export)
        {
            uint nameCount = U32(d, export + 24);
            if (nameCount > 65536) return null;
            if (Offset(sections, U32(d, export + 32)) is { } names)
                for (int i = 0; i < nameCount; i++)
                    if (Offset(sections, U32(d, names + i * 4)) is { } name)
                        exports.Add(AsciiZ(d, name));
        }

        var imports = new List<string>();
        // an import entry is 20 bytes with its DLL's name address at 12; a delay-load entry is 32 with it at 4
        if (directoryCount > 1) ReadImports(d, sections, U32(d, directories + 8), 20, 12, imports);
        if (directoryCount > 13) ReadImports(d, sections, U32(d, directories + 8 * 13), 32, 4, imports);
        return new PeImage(machine == MachineAmd64 && plus, exports, imports);
    }

    /// <summary>Add the DLL names of one import table, which ends at the entry with no name.</summary>
    private static void ReadImports(ReadOnlySpan<byte> d, List<(uint Va, uint Size, uint Raw)> sections, uint tableRva,
        int entrySize, int nameAt, List<string> into)
    {
        if (tableRva == 0 || Offset(sections, tableRva) is not { } table) return;
        for (int i = 0; i < MaxImports; i++)
        {
            uint nameRva = U32(d, table + i * entrySize + nameAt);
            if (nameRva == 0) return;
            if (Offset(sections, nameRva) is { } name && AsciiZ(d, name) is { Length: > 0 } dll
                && !into.Contains(dll, StringComparer.OrdinalIgnoreCase))
                into.Add(dll);
        }
    }

    /// <summary>The file offset an in-memory address maps to, or null when no section holds it.</summary>
    private static int? Offset(List<(uint Va, uint Size, uint Raw)> sections, uint rva)
    {
        foreach (var (va, size, raw) in sections)
            if (rva >= va && rva - va < size)
                return checked((int)(rva - va + raw));
        return null;
    }

    private static string AsciiZ(ReadOnlySpan<byte> d, int start)
    {
        int end = start;
        while (d[end] != 0 && end - start < 512) end++;
        return Encoding.ASCII.GetString(d[start..end]);
    }

    private static ushort U16(ReadOnlySpan<byte> d, int at) => BinaryPrimitives.ReadUInt16LittleEndian(d.Slice(at, 2));

    private static uint U32(ReadOnlySpan<byte> d, int at) => BinaryPrimitives.ReadUInt32LittleEndian(d.Slice(at, 4));
}
