using System;
using System.Threading;
using EpiphyllumModLoader.App.ViewModels;
using EpiphyllumModLoader.Core.Migoto;
using Xunit;
using LoaderProof = EpiphyllumModLoader.App.ViewModels.MainWindowViewModel.LoaderProof;
using LoaderWait = EpiphyllumModLoader.App.ViewModels.MainWindowViewModel.LoaderWait;

namespace EpiphyllumModLoader.Core.Tests;

/// <summary>
/// The decisions a launch makes about the 3DMigoto loader: whether to start one at all, when the one it
/// started counts as up, and whether it is still up when the game is about to start. Starting a loader with
/// administrator rights needs a person at the Windows prompt, so that part is not run here.
/// </summary>
public class LaunchLoaderTests
{
    [Theory]
    // nothing running: start this app's loader
    [InlineData(false, false, false, LoaderEntry.Start)]
    // this app's loader is up: use it, whatever else is true
    [InlineData(true, false, true, LoaderEntry.UseRunning)]
    [InlineData(true, true, true, LoaderEntry.UseRunning)]
    // the lock is taken and no process is this app's: a loader this app can't see by name holds it
    [InlineData(false, false, true, LoaderEntry.OtherLoader)]
    // a loader from another install, or one whose exe can't be read
    [InlineData(false, true, true, LoaderEntry.OtherLoader)]
    [InlineData(false, true, false, LoaderEntry.OtherLoader)]
    public void Another_installs_loader_stops_the_launch_and_this_apps_own_is_used(bool ownRunning,
        bool otherNamedRunning, bool lockHeld, LoaderEntry expected) =>
        Assert.Equal(expected, LoaderInstance.Decide(ownRunning, otherNamedRunning, lockHeld));

    [Fact]
    public void The_lock_reads_as_held_only_while_something_holds_it()
    {
        string name = @"Local\EpiphyllumTestLock-" + Guid.NewGuid().ToString("N");
        Assert.False(LoaderInstance.LockHeld(name));

        using (new Mutex(false, name))
            Assert.True(LoaderInstance.LockHeld(name));

        Assert.False(LoaderInstance.LockHeld(name));
    }

    [Fact]
    public void A_running_process_names_the_exe_it_was_started_from()
    {
        Assert.Equal(Environment.ProcessPath, LoaderInstance.ImagePath(Environment.ProcessId), ignoreCase: true);
        Assert.Null(LoaderInstance.ImagePath(-1));
    }

    [Fact]
    public void A_started_loader_is_ready_while_it_is_up_and_stopped_once_it_has_been_gone_a_moment()
    {
        Assert.Equal(LoaderWait.Ready, MainWindowViewModel.LoaderWaitStep(loaderUp: true, TimeSpan.Zero));
        Assert.Equal(LoaderWait.KeepWaiting, MainWindowViewModel.LoaderWaitStep(loaderUp: false, TimeSpan.FromSeconds(1)));
        Assert.Equal(LoaderWait.Stopped, MainWindowViewModel.LoaderWaitStep(loaderUp: false, TimeSpan.FromSeconds(2)));
    }

    [Theory]
    [InlineData(true, true, false, true)]
    [InlineData(true, false, false, false)]
    [InlineData(false, false, true, true)]
    // another loader under the same name is not the one this launch started
    [InlineData(false, true, false, false)]
    public void The_game_starts_only_behind_the_loader_the_launch_accepted(bool wasAlreadyRunning, bool anyPidNamed,
        bool startedUp, bool expected) =>
        Assert.Equal(expected, MainWindowViewModel.LoaderStillConfirmed(
            wasAlreadyRunning ? LoaderProof.AlreadyRunning : LoaderProof.Started, anyPidNamed, startedUp));

    [Theory]
    [InlineData("[Loader]\nrequire_admin = true\n", true)]
    [InlineData("[Loader]\nRequire_Admin=1 ; needed to hook\n", true)]
    [InlineData("[Loader]\nrequire_admin = false\n", false)]
    [InlineData("[Loader]\nrequire_admin = 0\n", false)]
    [InlineData("[Loader]\n; require_admin = true\n", false)]
    [InlineData("[Loader]\ntarget = Game.exe\n", false)]
    public void The_loader_is_started_with_administrator_rights_when_its_ini_asks_for_them(string ini, bool expected) =>
        Assert.Equal(expected, MainWindowViewModel.RequiresAdmin(ini));

    [Theory]
    // this app turned it on and it now reads off: put it back
    [InlineData(true, GpuSkinningState.Off, true)]
    [InlineData(true, GpuSkinningState.On, false)]
    [InlineData(true, GpuSkinningState.Unknown, false)]
    // the user turned it off here, or this app never set it: leave it
    [InlineData(false, GpuSkinningState.Off, false)]
    [InlineData(null, GpuSkinningState.Off, false)]
    public void GPU_skinning_is_put_back_on_only_when_this_app_turned_it_on_and_it_reads_off(bool? lastSetTo,
        GpuSkinningState now, bool expected) =>
        Assert.Equal(expected, MainWindowViewModel.ShouldRestoreGpuSkinning(lastSetTo, now));
}
