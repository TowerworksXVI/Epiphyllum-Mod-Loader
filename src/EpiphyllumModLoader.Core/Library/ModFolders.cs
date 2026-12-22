using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace EpiphyllumModLoader.Core.Library;

/// <summary>One mod's folder: its key, where it is, and whether the host loads it. The key is the folder's
/// path below the mods folder with every disabled stem stripped, joined with <c>/</c>.</summary>
internal readonly record struct ModFolder(string Key, string Dir, bool Enabled);

/// <summary>
/// The one rule for which folders are mods. The host loads every ini below the mods folder at any depth, so a
/// user can sort mods into folders of their own (<c>Mods\Winter\Jacket</c>). Going down from the top, the
/// first folder that holds an ini or a json is a mod, and everything below it belongs to that mod. A folder
/// above it only groups mods and is not one itself.
///
/// <para>A top-level folder with files but no mod anywhere in it is still listed, as a mod under its own name,
/// so a package that landed without an ini stays visible and can be deleted. One with no files is not.</para>
///
/// Strictly read-only.
/// </summary>
internal static class ModFolders
{
    /// <summary>What joins the folder names in a key. No folder name can contain it.</summary>
    private const char KeySeparator = '/';

    /// <summary>Every mod below <paramref name="modsDir"/>.</summary>
    public static IEnumerable<ModFolder> In(string modsDir) => TopLevel(modsDir).SelectMany(InTopLevel);

    /// <summary>The folders directly in <paramref name="modsDir"/>, mods and grouping folders alike. Skips every
    /// <c>.</c>-prefixed folder: an imported mod can never be named that (the importer strips leading dots), so
    /// a dot-folder belongs to some tool rather than to a mod.</summary>
    public static IEnumerable<string> TopLevel(string modsDir) =>
        Directory.Exists(modsDir)
            ? Directory.GetDirectories(modsDir).Where(d => !Path.GetFileName(d).StartsWith('.'))
            : Array.Empty<string>();

    /// <summary>The mods in one folder of the mods folder: itself, or the ones it groups.</summary>
    public static IReadOnlyList<ModFolder> InTopLevel(string dir)
    {
        string name = Path.GetFileName(dir);
        string key = ModLibrary.KeyOf(name);
        if (key.Length == 0) return Array.Empty<ModFolder>();   // a folder named exactly the prefix names no mod

        var top = new ModFolder(key, dir, !ModLibrary.IsDisabled(name));
        var found = new List<ModFolder>();
        bool hasFiles = Scan(top, found);
        if (found.Count == 0 && hasFiles) found.Add(top);
        return found;
    }

    /// <summary>The mods in <paramref name="dir"/> with keys and states relative to it: a folder that is itself
    /// a mod answers one with an empty key. <paramref name="hasFiles"/> is whether anything but folders is in
    /// it.</summary>
    public static IReadOnlyList<ModFolder> Under(string dir, out bool hasFiles)
    {
        var found = new List<ModFolder>();
        hasFiles = Scan(new ModFolder("", dir, true), found);
        return found;
    }

    /// <summary>Add the mods at or below <paramref name="at"/> to <paramref name="found"/>. True when it
    /// holds anything but empty folders, as far as this can tell.</summary>
    private static bool Scan(ModFolder at, List<ModFolder> found)
    {
        FileSystemInfo[] entries;
        try { entries = new DirectoryInfo(at.Dir).GetFileSystemInfos(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Listed rather than left out: the host may be able to read what this can't.
            found.Add(at);
            return true;
        }

        if (entries.Any(e => e is FileInfo && MarksMod(e)))
        {
            found.Add(at);
            return true;
        }

        bool hasFiles = entries.Any(e => e is FileInfo && !IsFolderSettings(e));
        foreach (var sub in entries.OfType<DirectoryInfo>())
        {
            if (sub.Name.StartsWith('.')) continue;
            string name = ModLibrary.KeyOf(sub.Name);
            // Named exactly the prefix: there is no name for its mods to be turned on under.
            if (name.Length == 0) { hasFiles = true; continue; }

            var child = new ModFolder(at.Key.Length == 0 ? name : at.Key + KeySeparator + name, sub.FullName,
                at.Enabled && !ModLibrary.IsDisabled(sub.Name));
            // A link could lead back above itself, so it is one mod whatever is behind it.
            if (sub.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                found.Add(child);
                hasFiles = true;
            }
            else hasFiles |= Scan(child, found);
        }
        return hasFiles;
    }

    private static bool MarksMod(FileSystemInfo file) =>
        !IsFolderSettings(file) &&
        (file.Extension.Equals(".ini", StringComparison.OrdinalIgnoreCase)
         || file.Extension.Equals(".json", StringComparison.OrdinalIgnoreCase));

    /// <summary>Explorer writes a <c>desktop.ini</c> into a folder given an icon of its own.</summary>
    private static bool IsFolderSettings(FileSystemInfo file) =>
        file.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase);
}
