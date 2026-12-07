using System.IO;
using EpiphyllumModLoader.Core.Apply;
using EpiphyllumModLoader.Core.Tests.Support;
using Xunit;

namespace EpiphyllumModLoader.Core.Tests;

/// <summary>What a release extracted over an install made under the app's earlier name cleans up, and what
/// it leaves alone.</summary>
public class LegacyInstallTests
{
    private static string Touch(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "x");
        return path;
    }

    [Fact]
    public void The_old_exe_and_assemblies_go_and_everything_else_stays()
    {
        using var t = new TempDir();
        string oldExe = Touch(t.At("DollMI.exe"));
        string oldApp = Touch(t.At(@"app\DollMI.App.dll"));
        string oldCore = Touch(t.At(@"app\DollMI.Core.dll"));
        string oldSatellite = Touch(t.At(@"app\zh-Hans\DollMI.App.resources.dll"));
        string newExe = Touch(t.At("Epiphyllum Mod Loader.exe"));
        string newApp = Touch(t.At(@"app\EpiphyllumModLoader.App.dll"));
        string library = Touch(t.At(@"app\Avalonia.dll"));
        string settings = Touch(t.At("app_config.json"));
        string mod = Touch(t.At(@"3dmigoto\Mods\DollMI.outfit\mod.ini"));

        LegacyInstall.RemoveLeftovers(t.Root);

        Assert.False(File.Exists(oldExe));
        Assert.False(File.Exists(oldApp));
        Assert.False(File.Exists(oldCore));
        Assert.False(File.Exists(oldSatellite));
        Assert.True(File.Exists(newExe));
        Assert.True(File.Exists(newApp));
        Assert.True(File.Exists(library));
        Assert.True(File.Exists(settings));
        Assert.True(File.Exists(mod));
    }

    [Fact]
    public void A_folder_without_the_release_layout_is_left_alone()
    {
        using var t = new TempDir();
        string exe = Touch(t.At("DollMI.exe"));

        LegacyInstall.RemoveLeftovers(t.Root);

        Assert.True(File.Exists(exe));
    }
}
