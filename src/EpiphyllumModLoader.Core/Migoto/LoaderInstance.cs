using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace EpiphyllumModLoader.Core.Migoto;

/// <summary>What a launch does about a 3DMigoto loader that may already be running.</summary>
public enum LoaderEntry
{
    /// <summary>No loader is running: start this app's.</summary>
    Start,
    /// <summary>This app's own loader is already up: use it.</summary>
    UseRunning,
    /// <summary>A loader that isn't this app's is running. Only one runs at a time, so this app's can't.</summary>
    OtherLoader,
}

/// <summary>
/// The 3DMigoto loader allows one copy of itself per sign-in: the first thing it does is take a named lock,
/// and a second copy that finds the lock taken stops on an error and waits for a key. That second copy is
/// still a running process under the loader's name, so nothing a launch reads afterwards tells it from a
/// working loader. The lock is therefore read before anything is started.
/// </summary>
public static class LoaderInstance
{
    /// <summary>The lock every 3DMigoto loader takes, whatever game it serves.</summary>
    public const string LockName = @"Local\3DMigotoLoader";

    /// <summary>Whether a loader holds the lock. One started with administrator rights holds a lock this
    /// process is refused, and a refusal is as good as a look: only something that exists can refuse.</summary>
    public static bool LockHeld() => LockHeld(LockName);

    /// <summary><see cref="LockHeld()"/> for a lock of any name.</summary>
    internal static bool LockHeld(string name)
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            if (!Mutex.TryOpenExisting(name, out Mutex? held)) return false;
            held.Dispose();
            return true;
        }
        catch (UnauthorizedAccessException) { return true; }
        catch (Exception e) when (e is System.IO.IOException or WaitHandleCannotBeOpenedException) { return false; }
    }

    /// <summary>The decision, on what was read before the start.</summary>
    /// <param name="ownRunning">A process running from this app's own loader exe.</param>
    /// <param name="otherNamedRunning">A process under the loader's name that is another install's, or whose
    /// exe can't be read.</param>
    /// <param name="lockHeld">The loader lock is taken.</param>
    public static LoaderEntry Decide(bool ownRunning, bool otherNamedRunning, bool lockHeld) =>
        ownRunning ? LoaderEntry.UseRunning
        : otherNamedRunning || lockHeld ? LoaderEntry.OtherLoader
        : LoaderEntry.Start;

    /// <summary>The exe a running process was started from, or null when it can't be read. Asks for no more
    /// than a process running with administrator rights gives one that isn't.</summary>
    public static string? ImagePath(int pid)
    {
        if (!OperatingSystem.IsWindows()) return null;
        IntPtr process = OpenProcess(QueryLimitedInformation, false, pid);
        if (process == IntPtr.Zero) return null;
        try
        {
            var buffer = new StringBuilder(1024);
            int size = buffer.Capacity;
            return QueryFullProcessImageName(process, 0, buffer, ref size) ? buffer.ToString(0, size) : null;
        }
        finally { CloseHandle(process); }
    }

    private const int QueryLimitedInformation = 0x1000;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(int access, bool inherit, int pid);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
}
