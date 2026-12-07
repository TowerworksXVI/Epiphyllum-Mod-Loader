using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EpiphyllumModLoader.Core;
using EpiphyllumModLoader.Core.Migoto;

namespace EpiphyllumModLoader.App.ViewModels;

/// <summary>
/// The header's Launch action: 3DMigoto first, then the game. 3DMigoto hooks the game process as it starts
/// and cannot attach to one already running, so the order is the whole point of the button.
/// </summary>
public partial class MainWindowViewModel
{
    /// <summary>How long the confirmed loader gets before the game starts. 3DMigoto publishes no readiness
    /// signal a caller can wait on, so the gap is a fixed wait, measured from the confirmation.</summary>
    private static readonly TimeSpan LoaderWarmup = TimeSpan.FromSeconds(5);

    /// <summary>How often the wait re-checks the loader's processes.</summary>
    private static readonly TimeSpan LoaderPollInterval = TimeSpan.FromMilliseconds(500);

    /// <summary>How long the started loader may be missing from the process table before it is read as
    /// stopped. Its handle and the table are read at separate moments, so one empty read is not an exit.</summary>
    private static readonly TimeSpan LoaderGoneGrace = TimeSpan.FromSeconds(2);

    /// <summary>What the bundled host reads as on disk. ONE read behind two surfaces: the Launch gate's
    /// "is there a loader to start" and the status bar's health readout.</summary>
    private HostHealth _host;

    /// <summary>Re-take the host read and re-raise everything standing on it. The host's files change only
    /// when Settings updates them, so this is read at startup and after an update rather than per binding.</summary>
    private void RefreshHostHealth()
    {
        _host = MigotoHost.Check();
        OnPropertyChanged(nameof(HealthText));
        RaiseLaunchGate();
    }

    /// <summary>Re-raise the Launch gate — its enablement, its reason, and the tip that shows the reason.</summary>
    private void RaiseLaunchGate()
    {
        OnPropertyChanged(nameof(LaunchDisabledReason));
        OnPropertyChanged(nameof(CanLaunchGame));
        OnPropertyChanged(nameof(LaunchButtonTip));
    }

    /// <summary>The status bar's health readout: what the bundled host is missing, if anything. The glyph
    /// carries severity, so the text is the detail.</summary>
    public string HealthText =>
        !_host.LoaderPresent || !_host.DllPresent ? Strings.HealthFilesMissing
        : !_host.IniPresent ? Strings.HealthConfigMissing
        : !_host.HookPresent ? Strings.HealthHookNotSet
        : Strings.HealthReady;

    /// <summary>What the launch is doing, or why it failed. Its own channel beside the button: the toast
    /// carries the library's own messages, which a launch must not overwrite.</summary>
    [ObservableProperty] private StatusFacet _launchStatus = StatusFacet.None;

    /// <summary>Every terminal launch failure short of the game's own start carries this: which stage failed
    /// says nothing about whether the game came up, and the header shows the label alone. "Game didn't launch"
    /// already says it and takes none.</summary>
    private static string NotLaunched(string label) => Strings.LaunchNotLaunched(label);

    /// <summary>A launch is in flight — the button stays off until it finishes, so a second click can't
    /// start a second loader (3DMigoto refuses one anyway, with its own error).</summary>
    [ObservableProperty] private bool _isLaunching;

    partial void OnIsLaunchingChanged(bool value) => OnPropertyChanged(nameof(CanLaunchGame));

    /// <summary>Why the Launch action is off while a watch follows a live game. 3DMigoto hooks the game as it
    /// starts and cannot attach to one already up, so a second launch behind this one has nothing to
    /// offer.</summary>
    internal static string GameAlreadyRunning => Strings.LaunchGateGameRunning;

    /// <summary>Why the Launch action is off, or null when it can run. A game this app is watching outranks
    /// the configuration gates: those describe what a launch would need, and this one is why there is nothing
    /// to launch.</summary>
    public string? LaunchDisabledReason =>
        IsWatchingLaunchedGame ? GameAlreadyRunning
        // HookPresent is deliberately not part of this: a host whose ini names no hook still starts, and the
        // status bar warns that mods may not load. The three files are what a launch cannot do without.
        : LaunchGate.Reason(IsGameFound, _host is { LoaderPresent: true, DllPresent: true, IniPresent: true });
    public bool CanLaunchGame => !IsBusy && !IsLaunching && LaunchDisabledReason is null;
    /// <summary>What Launch does, or why it's off (shown on the disabled button).</summary>
    public string LaunchButtonTip => LaunchDisabledReason ?? LaunchGate.Ready;

    /// <summary>Start 3DMigoto, wait for it, then start the game. A Steam-library install starts through
    /// <c>steam://rungameid/&lt;appid&gt;</c> so Steam owns the single launch; a standalone install starts
    /// the exe directly. Each stage reports on <see cref="LaunchStatus"/>; a failing stage stops the
    /// sequence and names itself.
    ///
    /// <para>A loader that isn't this app's own stops the launch before anything starts: only one 3DMigoto
    /// loader runs at a time (<see cref="LoaderInstance"/>), and a game started behind a loader that
    /// refused to run comes up unmodded.</para>
    ///
    /// <para>When the loader's <c>d3dx.ini</c> sets <c>require_admin</c>, this app starts it with
    /// administrator rights itself, so the process it starts IS the loader. Left to elevate itself, the
    /// loader re-launches while still holding its lock, and the elevated copy can find that lock taken and
    /// stop. Starting it elevated also covers a loader exe marked to run as administrator, and gives a
    /// refused Windows prompt an error of its own.</para>
    ///
    /// <para>Process starts, the launch-plan resolve and the loader's own ini read all run off the UI
    /// thread: a shell execute blocks for as long as the UAC prompt stands, and the window must keep
    /// painting.</para>
    ///
    /// <para>A host whose ini carries an active <c>launch</c> starts the game ITSELF the moment it is up, so
    /// this starts only the loader. Starting the game as well would bring up a second copy — or hand the
    /// first one to a launcher that already owns it — and the player would be looking at two windows with no
    /// idea which one is hooked.</para></summary>
    [RelayCommand]
    private async Task LaunchGameAsync()
    {
        if (!CanLaunchGame) return;
        // The loader is the bundled host's own exe, so there is no path to read from settings.
        string loader = MigotoHost.LoaderExe;
        string loaderName = Path.GetFileNameWithoutExtension(loader);
        string gameDir = _paths.GameDir;
        if (await Task.Run(() => GameLauncher.Resolve(gameDir)) is not { } plan)
        {
            LaunchStatus = StatusFacet.Bad(NotLaunched(Strings.LaunchNoExe), Strings.LaunchNoExeDetail(gameDir));
            return;
        }

        IsLaunching = true;
        Process? migoto = null;
        try
        {
            // A game update since this app started may have turned GPU skinning off; the game is about to
            // read it.
            await RestoreGpuSkinningAsync();
            LaunchStatus = StatusFacet.Loading(Strings.LaunchStartingMigoto);
            // Read before anything starts: it decides whether this launch starts the game at all, and with
            // it WHEN the game's pids have to be read. A host that starts the game itself can have it up
            // before the warmup ends, so the snapshot the watch measures against is taken here — after the
            // loader is running it would already carry the game this launch brought up, and the watch would
            // follow nothing.
            // The bundled ini carries no active launch=, so this is true only for a host ini the user edited.
            bool loaderStartsGame = await Task.Run(() => MigotoIni.Read(loader).StartsTheGame);
            string gameName = plan.ProcessName;
            var gameBefore = loaderStartsGame
                ? await Task.Run(() => PidsNamed(gameName))
                : null;
            // The loader's pids as they stand BEFORE anything is started: both the entry read and the set the
            // wait tells this launch's loader from.
            var before = await Task.Run(() => PidsNamed(loaderName));
            LoaderProof proof;
            switch (await Task.Run(() => EntryFor(loader, before)))
            {
                case LoaderEntry.OtherLoader:
                    LaunchStatus = StatusFacet.Bad(NotLaunched(Strings.LaunchOtherLoader), Strings.LaunchOtherLoaderDetail);
                    return;
                case LoaderEntry.UseRunning:
                    // This app's loader is already up, so no second one is started.
                    LaunchStatus = StatusFacet.Loading(Strings.LaunchMigotoAlreadyRunning);
                    proof = LoaderProof.AlreadyRunning;
                    break;
                default:
                    bool elevate = !IsElevated() && await Task.Run(() => LoaderSelfElevates(loader));
                    LaunchStatus = StatusFacet.Loading(elevate ? Strings.LaunchWaitingPermission : Strings.LaunchStartingMigoto);
                    try
                    {
                        // Its own folder as the working directory: the loader reads its ini from there.
                        migoto = await Task.Run(() => Process.Start(new ProcessStartInfo(loader)
                        {
                            UseShellExecute = true,
                            WorkingDirectory = Path.GetDirectoryName(loader)!,
                            Verb = elevate ? "runas" : "",
                        }));
                    }
                    catch (Win32Exception e) when (e.NativeErrorCode == PromptRefused)
                    {
                        LaunchStatus = StatusFacet.Bad(NotLaunched(Strings.LaunchPermissionDeclined),
                            Strings.LaunchPermissionDeclinedDetail);
                        return;
                    }
                    catch (Exception e)
                    {
                        LaunchStatus = StatusFacet.Bad(NotLaunched(Strings.LaunchMigotoDidntStart), $"{loader} · {e.Message}");
                        return;
                    }

                    LaunchStatus = StatusFacet.Loading(Strings.LaunchStartingMigoto);
                    if (await WaitForLoaderAsync(loaderName, migoto, before) == LoaderWait.Stopped)
                    {
                        // 3DMigoto hooks the game as it starts, so no loader up means the game would come up
                        // unmodded. Say so instead of launching it.
                        KillStartedProcess(migoto);
                        LaunchStatus = StatusFacet.Bad(NotLaunched(Strings.LaunchMigotoStopped),
                            Strings.LaunchMigotoStoppedDetail);
                        return;
                    }
                    LaunchStatus = StatusFacet.Loading(Strings.LaunchMigotoUp);
                    proof = LoaderProof.Started;
                    break;
            }

            // The loader publishes no hook-ready signal, so the warmup is a fixed pause on a CONFIRMED loader.
            await Task.Delay(LoaderWarmup);

            // The warmup is a window the loader can die in, and nothing else reads the process table between
            // the confirmation and the game's start. A game started behind a dead loader comes up unmodded
            // under a ✓, so the confirmation is re-taken here on the same terms it was made.
            var (anyNamed, startedUp) = await Task.Run(() =>
                (PidsNamed(loaderName).Count > 0, StartedLoaderUp(loaderName, migoto, before)));
            if (!LoaderStillConfirmed(proof, anyNamed, startedUp))
            {
                KillStartedProcess(migoto);
                LaunchStatus = StatusFacet.Bad(NotLaunched(Strings.LaunchMigotoStopped),
                    Strings.LaunchMigotoStoppedDetail);
                return;
            }

            // A host that starts the game itself, that was ALREADY up when the button was pressed, with the
            // game already among the pids read at the entry: this launch starts nothing, and the copy on
            // screen is the one that host started.
            bool gameAlreadyUp = HostAlreadyStartedGame(proof == LoaderProof.AlreadyRunning,
                gameBefore is { Count: > 0 });

            StatusFacet launched;
            if (loaderStartsGame)
            {
                launched = gameAlreadyUp ? GameAlreadyStartedLine : LoaderStartsGameLine;
            }
            else
            {
                LaunchStatus = StatusFacet.Loading(Strings.LaunchLaunchingGame);
                // The game's pids as they stand BEFORE the start, so a copy that was already up cannot pass
                // for the one this launch brings. Read here rather than at the entry: the loader wait sits
                // between, and a game started during it is not this launch's.
                gameBefore = await Task.Run(() => PidsNamed(gameName));
                try
                {
                    (await Task.Run(() => Process.Start(new ProcessStartInfo(plan.Target) { UseShellExecute = true })))
                        ?.Dispose();
                }
                catch (Exception e)
                {
                    LaunchStatus = StatusFacet.Bad(Strings.LaunchGameDidntLaunch, $"{plan.Target} · {e.Message}");
                    return;
                }
                launched = plan.Note is { } note
                    ? StatusFacet.Warn(Strings.LaunchGameLaunched, note)
                    : StatusFacet.Good(Strings.LaunchGameLaunched);
            }
            LaunchStatus = launched;
            // The start hands back no game process — through Steam it is the client's, and a host that
            // starts the game itself never hands one over at all — so the watch follows the game by NAME
            // among the pids the snapshot did not carry. The line just written goes with it, so the exit can
            // retire it without clobbering a newer one.
            //
            // When nothing was started the snapshot is EMPTY, which makes the game already up the pid the
            // watch adopts: the launch reads running at once, and the exit re-reads the library the same way
            // it does behind a start of this app's own. Following the entry snapshot instead would hunt for
            // its whole appear window for a process that is never coming.
            if (gameName.Length > 0)
                _ = WatchLaunchedGameAsync(gameName,
                    gameAlreadyUp ? new HashSet<int>() : gameBefore ?? new HashSet<int>(),
                    WatchedStartKind(plan.Kind, loaderStartsGame), launched);
        }
        finally
        {
            migoto?.Dispose();
            IsLaunching = false;
        }
    }

    /// <summary>What the launch reports for a host that starts the game itself: this app started only the
    /// loader, and the game is on its way from somewhere the app doesn't drive. The label says the state
    /// rather than claiming a start this app didn't make; the detail says why nothing else is coming, so the
    /// wait doesn't read as the button having done half its job.</summary>
    internal static StatusFacet LoaderStartsGameLine => StatusFacet.Good(Strings.LaunchLoaderStartsGame)
        with { Detail = Strings.LaunchLoaderStartsGameDetail };

    /// <summary>What the launch reports when the whole sequence had nothing left to do: a host that starts
    /// the game itself was already up, and the game it started is already running. Saying it is STARTING
    /// would promise something no one is going to do.</summary>
    internal static StatusFacet GameAlreadyStartedLine => StatusFacet.Good(Strings.LaunchGameAlreadyRunning)
        with { Detail = Strings.LaunchGameAlreadyRunningDetail };

    /// <summary>Whether a launch behind a host that starts the game itself has anything left to start. The
    /// two readings are taken BEFORE anything is started: a loader that was already up had already had its
    /// chance to start the game, and a game standing at that same moment is the copy it started. Nothing in
    /// the sequence starts a process in that state, so the launch reports what is running rather than
    /// announcing a start and then watching its whole appear window for a pid that never comes.
    ///
    /// <para>Only asked where the HOST owns the game start. When this app starts the game, the snapshot is
    /// what tells its own copy from one that was already up, and a game already running is no reason not to
    /// start the one the player just asked for.</para></summary>
    internal static bool HostAlreadyStartedGame(bool loaderWasAlreadyRunning, bool gameAlreadyUp) =>
        loaderWasAlreadyRunning && gameAlreadyUp;

    // ---- the game this app launched -----------------------------------------------------------------

    /// <summary>How long the watch gives the game's own process to appear. A Steam launch goes through the
    /// client first, and the client may still have an update to apply before the game runs at all.</summary>
    private static readonly TimeSpan GameAppearLimit = TimeSpan.FromMinutes(5);

    /// <summary>How often the game watch re-reads the process table.</summary>
    private static readonly TimeSpan GameWatchPollInterval = TimeSpan.FromSeconds(2);

    /// <summary>How long a followed pid may live before its exit is read as the game closing. A shorter life
    /// than this is what a launcher's handoff looks like — the exe start Steam answers by starting its own
    /// copy — so the watch waits for the replacement instead of reporting an exit.</summary>
    private static readonly TimeSpan GameReArmGrace = TimeSpan.FromSeconds(30);

    private bool _watchingLaunchedGame;

    /// <summary>A watch is following a game this app started. One at a time: a watch begun while one is
    /// already running is dropped. It gates the Launch button for the whole time the game is up — 3DMigoto
    /// can't hook a running game, so a second launch is no remedy.</summary>
    internal bool IsWatchingLaunchedGame
    {
        get => _watchingLaunchedGame;
        set
        {
            if (_watchingLaunchedGame == value) return;
            _watchingLaunchedGame = value;
            RaiseLaunchGate();
        }
    }

    /// <summary>Follow the game this launch started: keep the Launch button off while it is up, and re-read
    /// the library when it exits.
    ///
    /// <para>The pid followed is one carrying the game's name that <paramref name="before"/> does not list —
    /// a name snapshot, not ownership: a copy the user starts inside the appear window is adopted just the
    /// same, and a launch that started nothing hands an EMPTY snapshot so the game already up is what gets
    /// followed. A pid that dies within <see cref="GameReArmGrace"/> of appearing is read as a launcher
    /// handoff, not an exit: the watch re-snapshots and waits once more, briefly. A process that never
    /// appears reports nothing — a launch Steam swallowed has no running game to announce.</para></summary>
    private async Task WatchLaunchedGameAsync(string processName, IReadOnlySet<int> before,
        GameLauncher.LaunchKind kind, StatusFacet launchLine)
    {
        if (IsWatchingLaunchedGame) return;
        IsWatchingLaunchedGame = true;
        try
        {
            var known = before;
            var appearLimit = GameAppearLimit;
            bool reArmed = false, followed = false;
            while (true)
            {
                int pid = await WaitForGamePidAsync(processName, known, appearLimit);
                if (pid == NoPid) break;
                followed = true;
                var lived = Stopwatch.StartNew();
                while (await Task.Run(() => PidsNamed(processName).Contains(pid)))
                    await Task.Delay(GameWatchPollInterval);
                if (!ShouldReArm(lived.Elapsed, kind, reArmed)) break;
                reArmed = true;
                // the replacement is what the launcher starts NEXT, so the pids standing now are what it is
                // not — including the dead one, which the table may not have released yet
                known = await Task.Run(() => PidsNamed(processName));
                appearLimit = GameReArmGrace;
            }
            if (followed) WatchedGameExited(launchLine);
        }
        catch (Exception)
        {
            // Nothing awaits this watch, so an unexpected process-API fault has no caller to surface on.
        }
        finally { IsWatchingLaunchedGame = false; }
    }

    /// <summary>What the watched game's exit settles: this launch's own line retires and the library is
    /// re-read, so a mod the player added or removed outside the app while it ran shows up.
    ///
    /// <para>Only THIS launch's own line retires (<paramref name="launchLine"/> by identity) — anything
    /// written since describes something newer, and a "Game launched" left standing over a closed game is
    /// exactly what the retirement is for.</para></summary>
    internal void WatchedGameExited(StatusFacet launchLine)
    {
        if (ReferenceEquals(LaunchStatus, launchLine)) LaunchStatus = StatusFacet.None;
        if (!IsBusy) ReconcileAndRefresh();
    }

    /// <summary>Which kind of start the watch is following. A host that starts the game itself starts the
    /// EXE — nothing hands it a steam:// uri — so the launcher may still answer by starting its own copy,
    /// and the watch has to wait past that handoff exactly as it does for a direct start of this app's own.
    /// The resolved plan describes how THIS app would have started the game, which in that case it
    /// didn't.</summary>
    internal static GameLauncher.LaunchKind WatchedStartKind(GameLauncher.LaunchKind planned,
        bool loaderStartsGame) =>
        loaderStartsGame ? GameLauncher.LaunchKind.DirectExe : planned;

    /// <summary>Whether a followed pid's exit is a launcher handoff rather than the game closing, as a
    /// pure decision. Only a direct exe start can be answered by a launcher starting its own copy (Steam
    /// does this for an install no appmanifest named), so such a pid dying inside
    /// <see cref="GameReArmGrace"/> is waited past ONCE — a second handoff is indistinguishable from a
    /// game that keeps crashing, and that must reach the player.</summary>
    internal static bool ShouldReArm(TimeSpan lived, GameLauncher.LaunchKind kind, bool alreadyReArmed) =>
        !alreadyReArmed && kind == GameLauncher.LaunchKind.DirectExe && lived < GameReArmGrace;

    /// <summary>The pid of the lowest-numbered process under <paramref name="processName"/> that
    /// <paramref name="known"/> does not carry, or <see cref="NoPid"/> when the wait reaches
    /// <paramref name="limit"/> with none. The reads run off the UI thread so the window keeps painting while
    /// it waits.</summary>
    private static async Task<int> WaitForGamePidAsync(string processName, IReadOnlySet<int> known, TimeSpan limit)
    {
        var since = Stopwatch.StartNew();
        while (since.Elapsed < limit)
        {
            int pid = await Task.Run(() => FirstPidOutside(PidsNamed(processName), known));
            if (pid != NoPid) return pid;
            await Task.Delay(GameWatchPollInterval);
        }
        return NoPid;
    }

    /// <summary>The Windows error a start gives when the permission prompt is refused.</summary>
    private const int PromptRefused = 1223;

    /// <summary>What the launch does about loaders already running: this app's own is used, another's
    /// stops the launch, none means start one. A process under the loader's name counts as this app's only
    /// when its exe reads as this app's loader.</summary>
    private static LoaderEntry EntryFor(string loader, IReadOnlySet<int> runningUnderItsName)
    {
        string own = Path.GetFullPath(loader);
        var paths = runningUnderItsName.Select(LoaderInstance.ImagePath).ToList();
        bool ownRunning = paths.Any(p => p is not null && string.Equals(Path.GetFullPath(p), own, StringComparison.OrdinalIgnoreCase));
        bool otherRunning = paths.Any(p => p is null || !string.Equals(Path.GetFullPath(p), own, StringComparison.OrdinalIgnoreCase));
        return LoaderInstance.Decide(ownRunning, otherRunning, LoaderInstance.LockHeld());
    }

    /// <summary>Poll until the started loader is confirmed or has stopped. Never returns
    /// <see cref="LoaderWait.KeepWaiting"/>. The process reads run off the UI thread so the window keeps
    /// painting.</summary>
    private static async Task<LoaderWait> WaitForLoaderAsync(string processName, Process? started,
        IReadOnlySet<int> before)
    {
        var since = Stopwatch.StartNew();
        TimeSpan? goneAt = null;
        while (true)
        {
            bool up = await Task.Run(() => StartedLoaderUp(processName, started, before));
            if (!up) goneAt ??= since.Elapsed;
            var step = LoaderWaitStep(up, goneAt is { } at ? since.Elapsed - at : TimeSpan.Zero);
            if (step is not LoaderWait.KeepWaiting) return step;
            await Task.Delay(LoaderPollInterval);
        }
    }

    /// <summary>Whether the loader this launch started is running: its own handle says so, or a process
    /// under its name that was not there before the start does. The second reading covers a handle this
    /// app can't read, which a process running with more rights than the app may give. A start that gave
    /// back no handle leaves nothing to watch and reads as up: reading it as stopped would fail a launch
    /// that is only slow to show its loader.</summary>
    private static bool StartedLoaderUp(string processName, Process? started, IReadOnlySet<int> before) =>
        started is null || StartedHandleAlive(started) || AnyPidOutside(PidsNamed(processName), before);

    /// <summary>What one tick of the loader wait decides.</summary>
    internal enum LoaderWait
    {
        /// <summary>Poll again.</summary>
        KeepWaiting,
        /// <summary>The loader is confirmed — warm it up, then start the game.</summary>
        Ready,
        /// <summary>The loader this launch started is gone.</summary>
        Stopped,
    }

    /// <summary>One tick of the loader wait, as a pure decision: a loader that is up is ready, and one that
    /// has been gone for <see cref="LoaderGoneGrace"/> has stopped.</summary>
    internal static LoaderWait LoaderWaitStep(bool loaderUp, TimeSpan sinceGone) =>
        loaderUp ? LoaderWait.Ready
        : sinceGone >= LoaderGoneGrace ? LoaderWait.Stopped
        : LoaderWait.KeepWaiting;

    /// <summary>What the launch accepted as its loader, so the warmup's re-read can re-test the same
    /// thing.</summary>
    internal enum LoaderProof
    {
        /// <summary>This app's loader was already up at the entry read; this launch started nothing.</summary>
        AlreadyRunning,
        /// <summary>The loader this launch started.</summary>
        Started,
    }

    /// <summary>Whether the loader confirmed before the warmup is still up, re-tested on the terms it was
    /// accepted on. False means the game must not be started: a loader that quit in the warmup window leaves
    /// an unmodded game behind a ✓.</summary>
    internal static bool LoaderStillConfirmed(LoaderProof proof, bool anyPidNamed, bool startedUp) =>
        proof switch
        {
            LoaderProof.AlreadyRunning => anyPidNamed,
            LoaderProof.Started => startedUp,
            _ => false,
        };

    /// <summary>The loader's own ini, beside its exe.</summary>
    private const string LoaderIniName = "d3dx.ini";

    /// <summary>The ini setting that makes the loader re-launch itself elevated.</summary>
    private const string RequireAdminKey = "require_admin";

    /// <summary>Whether the loader asks for administrator rights, from the <c>d3dx.ini</c> beside its exe.
    /// An ini that is missing or unreadable reads as no: the loader then starts as this app runs.</summary>
    internal static bool LoaderSelfElevates(string loaderExe)
    {
        try
        {
            var ini = Path.Combine(Path.GetDirectoryName(loaderExe)!, LoaderIniName);
            return File.Exists(ini) && RequiresAdmin(File.ReadAllText(ini));
        }
        catch (Exception) { return false; }
    }

    /// <summary>Whether an ini's text sets <see cref="RequireAdminKey"/> to a true value. A commented line
    /// is not a setting, <c>;</c> opens a comment, and an explicit false or 0 means what it says.</summary>
    internal static bool RequiresAdmin(string iniText)
    {
        foreach (var raw in iniText.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == ';') continue;
            if (!line.StartsWith(RequireAdminKey, StringComparison.OrdinalIgnoreCase)) continue;
            var rest = line[RequireAdminKey.Length..].TrimStart();
            if (!rest.StartsWith('=')) continue;
            var value = rest[1..].Trim();
            int comment = value.IndexOf(';');
            if (comment >= 0) value = value[..comment].TrimEnd();
            return !value.Equals("false", StringComparison.OrdinalIgnoreCase) && value != "0";
        }
        return false;
    }

    /// <summary>Whether this app runs elevated. Read once per launch rather than assumed: an elevated app's
    /// loader needs no prompt.</summary>
    private static bool IsElevated()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            return new System.Security.Principal.WindowsPrincipal(identity)
                .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch (Exception) { return false; }
    }

    /// <summary>What <see cref="FirstPidOutside"/> answers when no pid qualifies.</summary>
    internal const int NoPid = -1;

    /// <summary>The pids of every running process carrying <paramref name="processName"/>. Name enumeration
    /// needs no elevation, so an elevated loader is visible from this (unelevated) app; every handle the
    /// enumeration hands back is disposed.</summary>
    private static IReadOnlySet<int> PidsNamed(string processName)
    {
        Process[] found;
        try { found = Process.GetProcessesByName(processName); }
        catch (Exception) { return new HashSet<int>(); }
        try { return ReadablePids(found); }
        finally { foreach (var p in found) p.Dispose(); }
    }

    /// <summary>The pids of an enumeration's handles. A handle whose pid won't read is left out rather than
    /// failing the whole read: one unreadable entry says nothing about the rest.</summary>
    private static HashSet<int> ReadablePids(Process[] found)
    {
        var pids = new HashSet<int>();
        foreach (var p in found)
        {
            try { pids.Add(p.Id); }
            catch (Exception) { }
        }
        return pids;
    }

    /// <summary>Whether any of <paramref name="pids"/> is one <paramref name="known"/> does not carry: a
    /// process that appeared after the read <paramref name="known"/> was taken at.</summary>
    internal static bool AnyPidOutside(IEnumerable<int> pids, IReadOnlySet<int> known) =>
        FirstPidOutside(pids, known) != NoPid;

    /// <summary>The LOWEST pid in <paramref name="pids"/> that <paramref name="known"/> does not carry, or
    /// <see cref="NoPid"/> — the game watch has to follow one process. Lowest rather than enumeration
    /// order, which is the process table's: two candidates would otherwise make the watch follow a
    /// different one on each read.</summary>
    internal static int FirstPidOutside(IEnumerable<int> pids, IReadOnlySet<int> known)
    {
        int pick = NoPid;
        foreach (var pid in pids)
            if (!known.Contains(pid) && (pick == NoPid || pid < pick)) pick = pid;
        return pick;
    }

    /// <summary>Whether the process this app started is still alive, by its handle. A gone or unreadable
    /// handle counts as exited, and the process table is read beside it.</summary>
    private static bool StartedHandleAlive(Process? started)
    {
        try { return started is { HasExited: false }; }
        catch (Exception) { return false; }
    }

    /// <summary>Stop the process this app started, when it is still up after a wait that failed. The app owns
    /// that process, and leaving it standing would have the next launch read it as a loader already running.
    /// A kill that doesn't take changes nothing else about the failure.</summary>
    private static void KillStartedProcess(Process? started)
    {
        try
        {
            if (started is { HasExited: false }) started.Kill();
        }
        catch (Exception) { }
    }
}
