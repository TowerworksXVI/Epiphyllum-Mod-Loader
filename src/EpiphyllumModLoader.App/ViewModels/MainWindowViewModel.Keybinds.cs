using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using EpiphyllumModLoader.Core.Library;
using EpiphyllumModLoader.Core.Migoto;

namespace EpiphyllumModLoader.App.ViewModels;

public sealed record KeybindRow(ModKeybind Binding)
{
    public string Keys => Binding.Keys;
    public string ChangeTip => Binding.CanChange ? Strings.KeybindChange : Strings.KeybindReadOnly;
    public bool IsShared => Binding.SharedWith.Count > 0 || Binding.UsedByApp;
    public string SharedWith => AlsoUsedBy(Binding.SharedWith, Binding.UsedByApp);

    /// <summary>Who else fires on the same press: one line for the other active mods, one for the app's
    /// own in-game keys. Empty when nobody does.</summary>
    internal static string AlsoUsedBy(IReadOnlyList<string> mods, bool app)
    {
        var lines = new List<string>();
        if (mods.Count > 0) lines.Add(Strings.KeybindShared(string.Join(", ", mods)));
        if (app) lines.Add(Strings.KeybindSharedApp);
        return string.Join("\n", lines);
    }

    public string Action => Binding.Action switch
    {
        KeyAction.ToggleMod => Strings.KeybindToggleMod,
        KeyAction.Toggle => Strings.KeybindToggle,
        KeyAction.Hold => Strings.KeybindHold,
        KeyAction.Cycle => Strings.KeybindCycle,
        KeyAction.Previous => Strings.KeybindPrevious,
        KeyAction.SelectState when !string.IsNullOrWhiteSpace(Binding.StateLabel) => Binding.StateLabel,
        KeyAction.SelectState when Binding.StateNumber is int n => Strings.KeybindState(n),
        KeyAction.SelectState => Strings.KeybindSelect,
        _ => "",
    };
}

public sealed partial class MainWindowViewModel
{
    private CancellationTokenSource? _keybindRead;
    private ModKeybinds? _snapshot;

    public ModKeybinds.Choice? PreviewKeybind(KeybindRow row, string shortcut) =>
        _snapshot?.Preview(row.Binding, shortcut);

    public async Task ChangeKeybindAsync(KeybindRow row, string shortcut)
    {
        if (IsBusy) return;
        // The drawer can be re-read while the capture window is open, which retires its rows.
        if (_snapshot is not { } snapshot || !Keybinds.Contains(row)
            || snapshot.Preview(row.Binding, shortcut) is not { InUse: false })
        {
            ReportError(Strings.KeybindStale);
            return;
        }
        LastError = null;
        if (TryLockOrReport() is not { } mutex) return;
        IsBusy = true;
        try
        {
            if (await Task.Run(() => snapshot.TryChange(row.Binding, shortcut)))
                ShowToast(Strings.KeybindSaved);
            else ReportError(Strings.KeybindStale);
        }
        catch (Exception e)
        {
            ReportError(Strings.KeybindFailed(e.Message));
        }
        finally
        {
            mutex.Dispose();
            ReconcileAndRefresh();
            IsBusy = false;
        }
    }


    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasKeybinds))]
    private IReadOnlyList<KeybindRow> _keybinds = Array.Empty<KeybindRow>();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasKeybinds))]
    private bool _keybindsIncomplete;

    public bool HasKeybinds => Keybinds.Count > 0 || KeybindsIncomplete;

    partial void OnDetailsCardChanged(ModCardVm? value)
    {
        _keybindRead?.Cancel();
        _snapshot = null;
        Keybinds = Array.Empty<KeybindRow>();
        KeybindsIncomplete = false;
        // A search or character filter hides cards without turning their keys off.
        if (value is not null) _ = ReadKeybindsAsync(value.Entry, _allCards.Select(c => c.Entry).ToArray());
    }

    private async Task ReadKeybindsAsync(LibraryEntry selected, LibraryEntry[] all)
    {
        using var read = new CancellationTokenSource();
        _keybindRead = read;
        try
        {
            var result = await Task.Run(() => ModKeybinds.Read(selected, all, read.Token, MigotoHost.IniPath), read.Token);
            if (read.IsCancellationRequested) return;
            _snapshot = result;
            Keybinds = result.Rows.Select(binding => new KeybindRow(binding)).ToArray();
            KeybindsIncomplete = result.Incomplete;
        }
        catch (OperationCanceledException) when (read.IsCancellationRequested) { }
        finally
        {
            if (_keybindRead == read) _keybindRead = null;
        }
    }
}
