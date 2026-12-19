using System;
using System.Collections.Generic;
using System.IO;

namespace EpiphyllumModLoader.Core.Library;

internal static class ModIniFiles
{
    internal const long MaxBytes = 16L * 1024 * 1024;

    // The root can be an off mod whose details are open. The host's exclusions apply below it.
    internal static IEnumerable<string> Under(string root, Action? unreadable = null)
    {
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.TryPop(out var dir))
        {
            FileSystemInfo[] entries;
            try { entries = new DirectoryInfo(dir).GetFileSystemInfos(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                unreadable?.Invoke();
                continue;
            }
            foreach (var entry in entries)
            {
                if (ModLibrary.IsDisabled(entry.Name)) continue;
                if (entry is DirectoryInfo)
                {
                    if (!entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) pending.Push(entry.FullName);
                }
                else if (entry.Extension.Equals(".ini", StringComparison.OrdinalIgnoreCase))
                    yield return entry.FullName;
            }
        }
    }
}
