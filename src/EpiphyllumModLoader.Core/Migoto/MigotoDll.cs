using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace EpiphyllumModLoader.Core.Migoto;

/// <summary>A 3DMigoto build as its DLL names itself: the product name and version in its version
/// resource, such as <c>XXMI DLL (3Dmigoto)</c> and <c>1.2.3.0</c>.</summary>
public readonly record struct HostBuild(string Name, string Version)
{
    public override string ToString() => Version.Length == 0 ? Name : $"{Name} {Version}";
}

/// <summary>What a look at a <c>d3d11.dll</c> found: the build it is, or the reason it is not one this app
/// will install, as a sentence for the user.</summary>
public readonly record struct DllVerdict(HostBuild? Build, string? Problem);

/// <summary>What a host update asks about a DLL, behind an interface so the update's rules can be driven with
/// stand-in files.</summary>
public interface IDllReader
{
    /// <summary>Whether the file is a 3DMigoto build this app will install.</summary>
    DllVerdict Identify(string path);

    /// <summary>The DLLs the file imports from, by file name; empty when it isn't a readable DLL.</summary>
    IReadOnlyList<string> Imports(string path);

    /// <summary>Whether the file names Microsoft as its maker.</summary>
    bool IsMicrosofts(string path);

    /// <summary>Whether Windows finds a DLL by this name without the host folder's help.</summary>
    bool WindowsHas(string dllName);
}

/// <summary>The reader the app uses: each answer read from the file on disk, without loading it.</summary>
public sealed class DllReader : IDllReader
{
    private readonly string? _gameDir;

    /// <param name="gameDir">The game's folder when it is known. Windows looks there first for a DLL the
    /// game's process asks for by name.</param>
    public DllReader(string? gameDir = null) => _gameDir = string.IsNullOrWhiteSpace(gameDir) ? null : gameDir;

    public DllVerdict Identify(string path) => MigotoDll.Identify(path);

    public IReadOnlyList<string> Imports(string path) =>
        MigotoDll.ReadImage(path)?.Imports ?? Array.Empty<string>();

    public bool IsMicrosofts(string path)
    {
        try
        {
            return MigotoDll.ReadImage(path) is not null
                && (FileVersionInfo.GetVersionInfo(path).CompanyName ?? "").Contains("Microsoft", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    public bool WindowsHas(string dllName)
    {
        // An API set is a name Windows maps to a system DLL itself; no file by that name exists anywhere.
        if (dllName.StartsWith("api-ms-", StringComparison.OrdinalIgnoreCase)
            || dllName.StartsWith("ext-ms-", StringComparison.OrdinalIgnoreCase)) return true;
        return File.Exists(Path.Combine(Environment.SystemDirectory, dllName))
            || (_gameDir is not null && File.Exists(Path.Combine(_gameDir, dllName)));
    }
}

/// <summary>
/// Telling a 3DMigoto <c>d3d11.dll</c> from any other file by that name. A build is recognised on three
/// counts, each read from the file without running it: it is a 64-bit DLL, as the game is; its version
/// resource names 3Dmigoto, which every fork of it keeps in its product name or description; and it exports
/// the hook procedure the loader installs, without which the loader starts and the game comes up unmodded.
/// </summary>
public static class MigotoDll
{
    /// <summary>The proxy DLL's file name.</summary>
    public const string FileName = "d3d11.dll";

    /// <summary>The name every 3DMigoto fork keeps in its version resource.</summary>
    private const string Lineage = "3Dmigoto";

    /// <summary>The export the loader hooks the game with.</summary>
    private const string LoaderHook = "CBTProc";

    /// <summary>Nothing this app installs as a DLL comes near this; a larger file is not read.</summary>
    private const long MaxBytes = 256L * 1024 * 1024;

    /// <summary>The build in a host folder, or null when its DLL is missing or isn't recognised.</summary>
    public static HostBuild? Installed(string hostDir) => Identify(Path.Combine(hostDir, FileName)).Build;

    /// <summary>The headers of the file at <paramref name="path"/>, or null when it is missing, too large
    /// or not a DLL.</summary>
    internal static PeImage? ReadImage(string path)
    {
        try
        {
            return new FileInfo(path).Length > MaxBytes ? null : PeImage.Read(File.ReadAllBytes(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    /// <summary>Look at the DLL at <paramref name="path"/>.</summary>
    public static DllVerdict Identify(string path)
    {
        byte[] data;
        FileVersionInfo version;
        try
        {
            if (new FileInfo(path).Length > MaxBytes) return new DllVerdict(null, CoreStrings.HostDllNotPe);
            data = File.ReadAllBytes(path);
            version = FileVersionInfo.GetVersionInfo(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return new DllVerdict(null, CoreStrings.HostDllNotPe);
        }

        if (PeImage.Read(data) is not { } image) return new DllVerdict(null, CoreStrings.HostDllNotPe);
        if (!image.IsX64) return new DllVerdict(null, CoreStrings.HostDllNot64);
        string? name = Names(version.ProductName) ? version.ProductName
            : Names(version.FileDescription) ? version.FileDescription
            : null;
        if (name is null) return new DllVerdict(null, CoreStrings.HostDllNotMigoto);
        if (!image.Exports.Contains(LoaderHook)) return new DllVerdict(null, CoreStrings.HostDllNoHook);
        return new DllVerdict(
            new HostBuild(name.Trim(), (version.ProductVersion ?? version.FileVersion ?? "").Trim()), null);
    }

    private static bool Names(string? text) =>
        text is not null && text.Contains(Lineage, StringComparison.OrdinalIgnoreCase);
}
