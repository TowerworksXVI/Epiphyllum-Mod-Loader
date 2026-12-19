using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace EpiphyllumModLoader.Core.Library;

public sealed partial record ModKeybinds
{
    private List<(string Name, Binding Key)> OtherKeys { get; init; } = [];
    private List<Binding> OwnKeys { get; init; } = [];
    private List<Binding> HostKeys { get; init; } = [];

    private static string[] Sharing(Binding key, List<(string Name, Binding Key)> others) =>
        others.Where(o => key.Overlaps(o.Key)).Select(o => o.Name)
            .Distinct().Order(StringComparer.OrdinalIgnoreCase).ToArray();

    public sealed record Choice(string Keys, bool InUse, IReadOnlyList<string> SharedWith, bool UsedByApp);

    // A capture supplies one keyboard token, optionally preceded by held modifiers.
    // A plain key should not also fire on every modified version of that key.
    public Choice? Preview(ModKeybind current, string shortcut)
    {
        if (current.Location is null || !Rows.Contains(current) || string.IsNullOrWhiteSpace(shortcut)
            || !shortcut.All(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '_')) return null;
        var tokens = shortcut.Split(' ');
        if (tokens[..^1].Any(token => token is not ("CTRL" or "ALT" or "SHIFT"))
            || tokens[^1].Length == 0 || tokens[^1].StartsWith("NO_", StringComparison.OrdinalIgnoreCase)) return null;
        var key = Binding.From(Value(shortcut), KeyAction.Unknown);
        if (key is null || key.Label == current.Keys) return null;
        bool taken = OwnKeys.Any(k => k.Location != current.Location && key.Overlaps(k));
        return new(key.Label, taken, Sharing(key, OtherKeys), HostKeys.Any(key.Overlaps));
    }

    private static string Value(string shortcut) => shortcut.Contains(' ') ? shortcut : "no_modifiers " + shortcut;

    /// <summary>Replace one value in the installed copy. Refuse a stale drawer or a linked path.
    /// The caller holds the same library lock as an import or toggle.</summary>
    public bool TryChange(ModKeybind current, string shortcut)
    {
        if (current.Location is not { } source || Preview(current, shortcut) is not { InUse: false }) return false;
        string path = source.File;
        for (string? part = path; ; part = Path.GetDirectoryName(part))
        {
            if (part == null || File.GetAttributes(part).HasFlag(FileAttributes.ReparsePoint)) return false;
            if (part == source.Root) break;
        }

        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (input.Length > ModIniFiles.MaxBytes) return false;
        byte[] bytes = new byte[input.Length];
        input.ReadExactly(bytes);
        if (!SHA256.HashData(bytes).AsSpan().SequenceEqual(source.Digest)) return false;

        // A one-byte mapping for ASCII-compatible files preserves even legacy comments byte for
        // byte. For wide files use the BOM-selected encoding and verify the round trip first.
        using var reader = new StreamReader(new MemoryStream(bytes));
        reader.Peek();
        var encoding = reader.CurrentEncoding is UTF8Encoding ? Encoding.Latin1 : reader.CurrentEncoding;
        string text = encoding.GetString(bytes);
        if (!encoding.IsSingleByte && !encoding.GetBytes(text).AsSpan().SequenceEqual(bytes)) return false;
        int start = 0;
        for (int line = 1; line < source.Line; line++)
        {
            int end = text.AsSpan(start).IndexOfAny('\r', '\n');
            if (end < 0) return false;
            start += end + 1;
            if (text[start - 1] == '\r' && start < text.Length && text[start] == '\n') start++;
        }
        int eq = text.IndexOf('=', start);
        if (eq < 0) return false;
        start = eq + 1;
        while (start < text.Length && text[start] is ' ' or '\t') start++;
        if (!text.AsSpan(start).StartsWith(source.Value, StringComparison.Ordinal)) return false;
        string edited = text[..start] + Value(shortcut) + text[(start + source.Value.Length)..];

        string temp = Path.Combine(Path.GetDirectoryName(path)!, Path.GetRandomFileName() + ".tmp");
        var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (output) output.Write(encoding.GetBytes(edited));
            // Windows requires the target to be closed even for a same-directory rename.
            input.Dispose();
            File.Move(temp, path, overwrite: true);
            return true;
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
