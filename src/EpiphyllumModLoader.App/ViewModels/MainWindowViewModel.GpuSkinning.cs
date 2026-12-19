using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using EpiphyllumModLoader.Core;
using EpiphyllumModLoader.Core.Text;
using EpiphyllumModLoader.Core.Library;

namespace EpiphyllumModLoader.App.ViewModels;

/// <summary>The answers to the question asked when GPU skinning is off.</summary>
public enum GpuSkinningChoice { TurnOn, NotNow, DontAskAgain }

/// <summary>One question per import, keeping the two groups separate even in a mixed batch.</summary>
public sealed record GpuSkinningRequest(IReadOnlyList<string> Required, IReadOnlyList<string> Optional)
{
    internal static GpuSkinningRequest? ForImport(IEnumerable<LibraryEntry> added, GpuSkinningState state)
    {
        if (state != GpuSkinningState.Off) return null;
        var required = new List<string>();
        var optional = new List<string>();
        foreach (var mod in added)
        {
            if (mod.RequiresGpuSkinning) required.Add(mod.Name);
            else if (mod.SupportsGpuSkinning) optional.Add(mod.Name);
        }
        return required.Count + optional.Count == 0 ? null : new(required, optional);
    }
}

/// <summary>
/// Adding a mod that can use GPU skinning asks once if it is off. While any active mod needs it and it is off, the status bar
/// says so and clicking that asks again. "Don't ask again" ends both, for players who manage the setting some
/// other way; a marked mod's details drawer keeps its own line either way. Separately, the first launch that
/// finds it off asks once, so players learn about it before they add such a mod.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private GpuSkinningStatus _gpuSkinning = new(GpuSkinningState.Unknown, null);

    /// <summary>The setting as last read from the game folder.</summary>
    public GpuSkinningStatus GpuSkinning
    {
        get => _gpuSkinning;
        private set
        {
            if (_gpuSkinning == value) return;
            _gpuSkinning = value;
            OnPropertyChanged();
            RaiseGpuWarning();
        }
    }

    /// <summary>Whether Epiphyllum Mod Loader asks when an added mod can use GPU skinning.</summary>
    public bool AskGpuSkinning => _settings.AskGpuSkinning;

    /// <summary>What Epiphyllum Mod Loader last set GPU skinning to, or null if it never has.</summary>
    public bool? GpuSkinningSetTo => _settings.GpuSkinningSetTo;

    /// <summary>Re-read the setting from the game folder (cheap: one file of about a megabyte).</summary>
    public void RefreshGpuSkinning() => GpuSkinning = Core.GpuSkinning.Read(IsGameFound ? _paths.GameDir : null);

    /// <summary>The active mods that need GPU skinning.</summary>
    private List<ModCardVm> ActiveGpuMods => _allCards.Where(c => c.IsOn && c.Entry.RequiresGpuSkinning).ToList();

    /// <summary>The status-bar warning: GPU skinning is off, an active mod needs it, and the user hasn't
    /// asked to stop hearing about it.</summary>
    public bool ShowGpuWarning =>
        GpuSkinning.State == GpuSkinningState.Off && _settings.AskGpuSkinning && ActiveGpuMods.Count > 0;

    public string GpuWarningText
    {
        get
        {
            int n = ActiveGpuMods.Count;
            return Catalog.Plural(n, Strings.GpuWarning_One, Strings.GpuWarning_Other(n));
        }
    }

    private void RaiseGpuWarning()
    {
        OnPropertyChanged(nameof(ShowGpuWarning));
        OnPropertyChanged(nameof(GpuWarningText));
        foreach (var c in _allCards) c.RaiseGpuSkinning();
    }

    /// <summary>The names to ask about when the status-bar warning is clicked.</summary>
    public IReadOnlyList<string> ActiveGpuModNames => ActiveGpuMods.Select(c => c.Name).ToList();

    private GpuSkinningRequest? GpuModsToAskAbout(IEnumerable<LibraryEntry> added)
    {
        if (!_settings.AskGpuSkinning) return null;
        RefreshGpuSkinning();
        return GpuSkinningRequest.ForImport(added, GpuSkinning.State);
    }

    /// <summary>Act on the answer to the GPU skinning question.</summary>
    public async Task ApplyGpuSkinningChoiceAsync(GpuSkinningChoice choice)
    {
        switch (choice)
        {
            case GpuSkinningChoice.TurnOn:
                await SetGpuSkinningAsync(true);
                break;
            case GpuSkinningChoice.DontAskAgain:
                SetAskGpuSkinning(false);
                break;
        }
    }

    /// <summary>The one-time launch question: true when it should be asked now. It is settled without asking
    /// when the setting already reads on, or when the user already chose "Don't ask again" or turned it off
    /// through Epiphyllum Mod Loader. While the setting can't be read (no game folder yet) it stays open, to be asked at a
    /// later launch or once a game folder is set.</summary>
    public bool ShouldAskGpuSkinningAtLaunch()
    {
        if (_settings.GpuSkinningLaunchAsked) return false;
        RefreshGpuSkinning();
        if (GpuSkinning.State == GpuSkinningState.Unknown) return false;
        if (GpuSkinning.State == GpuSkinningState.Off && _settings.AskGpuSkinning && _settings.GpuSkinningSetTo != false)
            return true;
        // Nothing to ask. A failed save only means this is worked out again at the next launch.
        _settings.GpuSkinningLaunchAsked = true;
        _settings.Save(_paths.DataDir);
        return false;
    }

    /// <summary>Act on the answer to the launch question, then mark it settled — unless turning GPU skinning
    /// on failed (the game running, say): the failure is on the toast and the question comes back next launch.</summary>
    public async Task ApplyGpuSkinningLaunchChoiceAsync(GpuSkinningChoice choice)
    {
        _settings.GpuSkinningLaunchAsked = true;
        switch (choice)
        {
            case GpuSkinningChoice.TurnOn:
                // A successful switch saves the settings, this flag included.
                if (!await SetGpuSkinningAsync(true)) _settings.GpuSkinningLaunchAsked = false;
                break;
            case GpuSkinningChoice.DontAskAgain:
                SetAskGpuSkinning(false);
                break;
            default:
                var save = _settings.Save(_paths.DataDir);
                if (!save.Persisted) ReportError(Strings.GpuChoiceSessionOnly(save.Error));
                break;
        }
    }

    /// <summary>Remember whether to ask when an added mod can use GPU skinning.</summary>
    public void SetAskGpuSkinning(bool ask)
    {
        if (_settings.AskGpuSkinning == ask) return;
        _settings.AskGpuSkinning = ask;
        RaiseGpuWarning();
        var save = _settings.Save(_paths.DataDir);
        if (!save.Persisted) ReportError(Strings.GpuChoiceSessionOnly(save.Error));
    }

    /// <summary>Whether GPU skinning is put back on without asking: this app last turned it on, and it now
    /// reads off. The user asked for it on, and the game file that holds it is replaced by a game update.
    /// Turning it off in this app's Settings is what ends that.</summary>
    internal static bool ShouldRestoreGpuSkinning(bool? lastSetTo, GpuSkinningState now) =>
        lastSetTo == true && now == GpuSkinningState.Off;

    /// <summary>Put GPU skinning back on when <see cref="ShouldRestoreGpuSkinning"/> says so, at startup and
    /// before each launch. The toast says it was done, or why it couldn't be.</summary>
    public async Task RestoreGpuSkinningAsync()
    {
        if (_settings.GpuSkinningSetTo != true) return;
        RefreshGpuSkinning();
        if (ShouldRestoreGpuSkinning(_settings.GpuSkinningSetTo, GpuSkinning.State))
            await SetGpuSkinningAsync(true, Strings.GpuTurnedBackOn);
    }

    /// <summary>Turn the game's GPU skinning on or off, backing up the file first; refuses while the game
    /// runs. The result is reported on the toast, as <paramref name="done"/> when one is given; returns
    /// whether the game's setting changed.</summary>
    public async Task<bool> SetGpuSkinningAsync(bool on, string? done = null)
    {
        if (!IsGameFound)
        {
            ReportError(Strings.GpuNoGameFolderToast(on ? CoreStrings.GpuVerbTurnOn : CoreStrings.GpuVerbTurnOff));
            return false;
        }
        string game = _paths.GameDir, data = _paths.DataDir;
        string? process = GameLauncher.FindExe(game) is { } exe ? System.IO.Path.GetFileNameWithoutExtension(exe) : null;
        string? problem = await Task.Run(() => Core.GpuSkinning.Set(game, on, data,
            () => process is not null && PidsNamed(process).Count > 0));
        RefreshGpuSkinning();
        if (problem is not null)
        {
            ReportError(problem);
            return false;
        }
        _settings.GpuSkinningSetTo = on;
        var save = _settings.Save(_paths.DataDir);
        if (!save.Persisted)
            ReportError(on ? Strings.GpuNowOnSessionOnly(save.Error) : Strings.GpuNowOffSessionOnly(save.Error));
        else ShowToast(done ?? (on ? Strings.GpuNowOn : Strings.GpuNowOff));
        return true;
    }
}
