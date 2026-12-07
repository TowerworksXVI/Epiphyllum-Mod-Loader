using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using EpiphyllumModLoader.Core;
using EpiphyllumModLoader.Core.Apply;
using EpiphyllumModLoader.Core.Migoto;

namespace EpiphyllumModLoader.App.ViewModels;

/// <summary>
/// Settings' 3DMigoto build card: the address it updates from, and the update itself. The update is the one
/// thing Settings does before Close, because it reports as it goes and its result belongs beside the button
/// that started it.
/// </summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>The address the card opens on: the one last saved, or the default.</summary>
    public string HostSource => _settings.HostSource ?? HostUpdater.DefaultSource;

    /// <summary>The 3DMigoto build in the host folder, or null when its DLL is missing or isn't recognised.</summary>
    public static HostBuild? InstalledHostBuild() => MigotoDll.Installed(MigotoHost.HostDir);

    /// <summary>Remember the address in the card. An empty box, or the default typed out, stores nothing.</summary>
    public void SetHostSource(string? source)
    {
        string? stored = StoredSource(source);
        if (string.Equals(stored, _settings.HostSource, StringComparison.Ordinal)) return;
        _settings.HostSource = stored;
        var save = _settings.Save(_paths.DataDir);
        if (!save.Persisted) ReportError(Strings.HostSourceNotSaved(save.Error));
    }

    /// <summary>What <see cref="GameSettings.HostSource"/> holds for a typed address: null for an empty box
    /// or the default, with or without a trailing slash, in any case.</summary>
    internal static string? StoredSource(string? source)
    {
        string typed = (source ?? "").Trim();
        return typed.Length == 0 || string.Equals(typed.TrimEnd('/'), HostUpdater.DefaultSource,
            StringComparison.OrdinalIgnoreCase)
            ? null
            : typed;
    }

    /// <summary>Replace the bundled 3DMigoto with the build at <paramref name="source"/>. Runs off the UI
    /// thread under the library's lock, since the host folder holds the library; refuses while another job,
    /// a launch, the game or the loader is running. The address is remembered once it has installed, or
    /// proved to be what is installed already.</summary>
    public async Task<HostUpdateResult> UpdateHostAsync(string? source, IProgress<string> progress, CancellationToken cancel)
    {
        string address = string.IsNullOrWhiteSpace(source) ? HostUpdater.DefaultSource : source.Trim();
        if (IsBusy || IsLaunching) return Refused(Strings.LockBusy);
        using var mutex = LoaderLock.TryAcquire(_paths);
        if (mutex is null)
            return Refused(WritabilityPreflight.IsDirWritable(_paths.DataDir, out _) ? Strings.LockBusy : DataDirUnwritable);

        // The located install's exe name when there is one, and the supported release's name either way: a
        // game started by hand keeps the DLL open whether or not this app knows where it lives.
        string? located = IsGameFound && GameLauncher.FindExe(_paths.GameDir) is { } exe
            ? Path.GetFileNameWithoutExtension(exe)
            : null;
        string loader = Path.GetFileNameWithoutExtension(MigotoHost.LoaderExe);
        bool HostBusy() => PidsNamed(loader).Count > 0 || PidsNamed(GameLocator.ProcessName).Count > 0
            || (located is not null && PidsNamed(located).Count > 0);

        var settings = HostSettings;
        var dlls = new DllReader(IsGameFound ? _paths.GameDir : null);
        IsBusy = true;
        try
        {
            using var fetcher = new HttpReleaseFetcher();
            var result = await Task.Run(() => HostUpdater.RunAsync(address, MigotoHost.HostDir, settings, HostBusy,
                fetcher, progress, cancel, dlls));
            if (result.Status is HostUpdateStatus.Updated or HostUpdateStatus.AlreadyCurrent) SetHostSource(address);
            return result;
        }
        finally
        {
            RefreshHostHealth();
            IsBusy = false;
        }
    }

    private static HostUpdateResult Refused(string why) => new(HostUpdateStatus.Failed, why, null);
}
