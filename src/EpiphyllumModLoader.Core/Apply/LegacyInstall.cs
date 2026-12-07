using System;
using System.IO;

namespace EpiphyllumModLoader.Core.Apply;

/// <summary>
/// The app shipped as DollMI through version 0.2.0. Extracting a later release over one of those installs
/// leaves the old exe at the root and the old assemblies under <c>app\</c>, beside the files that replaced
/// them: an exe that starts a stale copy of the app against newer libraries. This removes them.
/// </summary>
public static class LegacyInstall
{
    private const string AppFolder = "app";
    private const string OldExe = "DollMI.exe";
    private const string OldAssemblies = "DollMI.*";

    /// <summary>Delete the old-name exe at <paramref name="durableRoot"/> and the old-name assemblies under
    /// its <c>app\</c> folder, satellite folders included. Only the release layout has an <c>app\</c> folder,
    /// so anywhere else this does nothing. A file that can't be deleted is left for the next start.</summary>
    public static void RemoveLeftovers(string durableRoot)
    {
        try
        {
            string app = Path.Combine(durableRoot, AppFolder);
            if (!Directory.Exists(app)) return;
            TryDelete(Path.Combine(durableRoot, OldExe));
            foreach (string file in Directory.GetFiles(app, OldAssemblies, SearchOption.AllDirectories))
                TryDelete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
    }

    private static void TryDelete(string file)
    {
        try { if (File.Exists(file)) File.Delete(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
