using System;
using System.IO;
using System.Linq;
using System.Text;
using EpiphyllumModLoader.App.ViewModels;
using EpiphyllumModLoader.App.Views;
using EpiphyllumModLoader.Core.Library;
using EpiphyllumModLoader.Core.Tests.Support;
using Xunit;

namespace EpiphyllumModLoader.Core.Tests;

/// <summary>
/// The game's GPU skinning setting (GpuSkinning.cs): finding the byte by the field stored before it, refusing
/// any file that isn't framed as expected, and changing it with a backup and a hash check. Synthetic game
/// folders only; the real install is never touched.
/// </summary>
public class GpuSkinningTests
{
    /// <summary>A settings file with the anchor framed as the game stores it: a 4-byte length of 25, the text,
    /// zero padding to a 4-byte boundary, then the setting. <paramref name="lead"/> shifts the anchor so the
    /// padding length varies.</summary>
    private static byte[] Settings(byte value, int lead = 8, int? length = null, byte pad = 0)
    {
        var bytes = new System.Collections.Generic.List<byte>(Enumerable.Repeat((byte)0xAB, lead));
        bytes.AddRange(BitConverter.GetBytes(length ?? GpuSkinning.Anchor.Length));
        bytes.AddRange(Encoding.ASCII.GetBytes(GpuSkinning.Anchor));
        while (bytes.Count % 4 != 0) bytes.Add(pad);
        bytes.Add(value);
        bytes.AddRange(Enumerable.Repeat((byte)0xCD, 64));
        return bytes.ToArray();
    }

    /// <summary>An install root holding Game.exe and Game_Data\globalgamemanagers.</summary>
    private static (string Root, string File) Install(TempDir t, byte[] settings)
    {
        string root = t.At("game");
        Directory.CreateDirectory(Path.Combine(root, "Game_Data"));
        File.WriteAllBytes(Path.Combine(root, "Game.exe"), new byte[] { 0x4D, 0x5A });
        string file = Path.Combine(root, "Game_Data", GpuSkinning.FileName);
        File.WriteAllBytes(file, settings);
        return (root, file);
    }

    [Theory]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    public void The_setting_is_read_after_the_anchor_whatever_its_padding(int lead)
    {
        using var t = new TempDir();
        var (root, _) = Install(t, Settings(1, lead));
        Assert.Equal(new GpuSkinningStatus(GpuSkinningState.On, null), GpuSkinning.Read(root));
    }

    [Fact]
    public void A_file_without_the_expected_framing_is_unknown_and_says_why()
    {
        using var t = new TempDir();
        foreach (var bad in new[]
        {
            Settings(0, length: 24),                                  // wrong length prefix
            Settings(0, lead: 9, pad: 7),                             // non-zero padding
            Settings(0).Concat(Settings(0)).ToArray(),                // the anchor twice
            Encoding.ASCII.GetBytes("no anchor here at all, nothing"),
        })
        {
            var (root, _) = Install(t, bad);
            var status = GpuSkinning.Read(root);
            Assert.Equal(GpuSkinningState.Unknown, status.State);
            Assert.Equal("The game's settings file isn't one Epiphyllum Mod Loader recognizes.", status.Problem);
        }
    }

    [Fact]
    public void A_setting_holding_neither_0_nor_1_is_refused()
    {
        using var t = new TempDir();
        var (root, file) = Install(t, Settings(7));
        Assert.Equal(GpuSkinningState.Unknown, GpuSkinning.Read(root).State);
        Assert.NotNull(GpuSkinning.Set(root, true, t.At("data"), () => false));
        Assert.Equal(Settings(7), File.ReadAllBytes(file));
    }

    [Fact]
    public void Turning_it_on_changes_that_one_byte_and_backs_up_the_file_as_it_was()
    {
        using var t = new TempDir();
        var before = Settings(0);
        var (root, file) = Install(t, before);

        Assert.Null(GpuSkinning.Set(root, true, t.At("data"), () => false));

        var after = File.ReadAllBytes(file);
        Assert.Equal(GpuSkinningState.On, GpuSkinning.Read(root).State);
        Assert.Equal(1, before.Zip(after).Count(p => p.First != p.Second));
        var backup = Assert.Single(Directory.GetFiles(Path.Combine(t.At("data"), GpuSkinning.BackupFolder)));
        Assert.Equal(before, File.ReadAllBytes(backup));
        Assert.False(File.Exists(file + ".epiphyllum-mod-loader-tmp"));
    }

    [Fact]
    public void Switching_back_and_forth_keeps_one_backup_per_distinct_file_and_never_overwrites_one()
    {
        using var t = new TempDir();
        var (root, _) = Install(t, Settings(0));

        GpuSkinning.Set(root, true, t.At("data"), () => false);
        GpuSkinning.Set(root, false, t.At("data"), () => false);
        GpuSkinning.Set(root, true, t.At("data"), () => false);

        var backups = Directory.GetFiles(Path.Combine(t.At("data"), GpuSkinning.BackupFolder))
            .Select(File.ReadAllBytes).ToList();
        Assert.Equal(2, backups.Count);                                 // the off file and the on file
        Assert.Contains(backups, b => b.SequenceEqual(Settings(0)));
        Assert.Contains(backups, b => b.SequenceEqual(Settings(1)));
    }

    [Fact]
    public void A_change_while_the_game_runs_is_refused_and_nothing_is_written()
    {
        using var t = new TempDir();
        var (root, file) = Install(t, Settings(0));

        string? problem = GpuSkinning.Set(root, true, t.At("data"), () => true);

        Assert.Equal("Cannot turn on GPU skinning while the game is running. Close the game and try again.", problem);
        Assert.Equal(Settings(0), File.ReadAllBytes(file));
        Assert.False(Directory.Exists(Path.Combine(t.At("data"), GpuSkinning.BackupFolder)));
    }

    [Fact]
    public void Setting_it_to_what_it_already_is_writes_nothing_and_never_asks_about_the_game()
    {
        using var t = new TempDir();
        var (root, _) = Install(t, Settings(1));

        Assert.Null(GpuSkinning.Set(root, true, t.At("data"),
            () => throw new InvalidOperationException("not asked when nothing changes")));
        Assert.False(Directory.Exists(Path.Combine(t.At("data"), GpuSkinning.BackupFolder)));
    }

    [Fact]
    public void No_game_folder_reads_as_unknown_with_the_fix()
    {
        Assert.Equal(new GpuSkinningStatus(GpuSkinningState.Unknown, "No game folder is set. Set it in Settings."),
            GpuSkinning.Read(null));
    }

    // ---- whether a mod needs it ------------------------------------------------

    private const string PlainIni = "[TextureOverrideBody]\nhash = 1234abcd\nvb0 = ResourceBody\n\n[ResourceBody]\nfilename = body.buf\n";
    private const string ResizingIni = "[TextureOverrideBody]\nhash = 1234abcd\noverride_byte_stride = 40\noverride_vertex_count = 17249\n";

    /// <summary>A mod folder with the given sidecar and ini files.</summary>
    private static string ModWith(TempDir t, string folder, string? sidecar, params (string File, string Text)[] inis)
    {
        string dir = t.At("Mods/" + folder);
        Directory.CreateDirectory(dir);
        if (sidecar is not null) File.WriteAllText(Path.Combine(dir, ModSidecar.FileName), sidecar);
        foreach (var (file, text) in inis)
        {
            string path = Path.Combine(dir, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }
        return dir;
    }

    [Theory]
    [InlineData("""{ "requires_gpu_skinning": true }""", true)]
    [InlineData("""{ "requires_gpu_skinning": false }""", false)]
    [InlineData("""{ "name": "x" }""", false)]
    [InlineData(null, false)]
    public void A_mod_whose_ini_shows_nothing_needs_GPU_skinning_only_when_its_sidecar_says_so(string? sidecar, bool expected)
    {
        using var t = new TempDir();
        string dir = ModWith(t, "jacket", sidecar, ("mod.ini", PlainIni));

        Assert.Equal(expected, ModLibrary.FromFolder(new("jacket", dir, true)).RequiresGpuSkinning);
    }

    [Theory]
    [InlineData("""{ "requires_gpu_skinning": false }""", false)]
    [InlineData("""{ "name": "x" }""", true)]
    [InlineData(null, true)]
    public void Without_a_marker_the_ini_text_decides_and_the_authors_marker_overrides_it(string? sidecar, bool expected)
    {
        using var t = new TempDir();
        string dir = ModWith(t, "jacket", sidecar, ("mod.ini", ResizingIni));

        Assert.Equal(expected, ModLibrary.FromFolder(new("jacket", dir, true)).RequiresGpuSkinning);
    }

    [Theory]
    [InlineData("""{ "supports_gpu_skinning": true }""", false, true)]
    [InlineData("""{ "requires_gpu_skinning": false, "supports_gpu_skinning": true }""", false, true)]
    [InlineData("""{ "requires_gpu_skinning": true, "supports_gpu_skinning": true }""", true, false)]
    [InlineData("""{ "supports_gpu_skinning": false }""", false, false)]
    public void Explicit_markers_decide_even_when_the_ini_contains_a_skinning_pass(
        string sidecar, bool required, bool optional)
    {
        using var t = new TempDir();
        var entry = ModLibrary.FromFolder(new("jacket", ModWith(t, "jacket", sidecar, ("mod.ini", ResizingIni)), true));
        Assert.Equal(required, entry.RequiresGpuSkinning);
        Assert.Equal(optional, entry.SupportsGpuSkinning);
    }

    [Fact]
    public void An_optional_mod_prompts_only_when_off_and_stays_optional_after_activation()
    {
        using var t = new TempDir();
        string dir = ModWith(t, "coat", """{ "supports_gpu_skinning": true }""", ("mod.ini", ResizingIni));
        string library = t.At("library");
        var imported = new ModImporter(library).Import(dir);
        Assert.True(imported.Accepted);
        var added = new[] { imported.Entry! };
        Assert.Null(GpuSkinningRequest.ForImport(added, GpuSkinningState.On));
        Assert.Null(GpuSkinningRequest.ForImport(added, GpuSkinningState.Unknown));
        var request = GpuSkinningRequest.ForImport(added, GpuSkinningState.Off)!;
        Assert.Empty(request.Required);
        Assert.Equal("coat", Assert.Single(request.Optional));
        Assert.Equal(App.Strings.GpuPromptOptionalOne("coat"), GpuSkinningPrompt.Describe(request));

        new ModLibrary(library).SetEnabled(imported.Key, true);
        var active = Assert.Single(new ModLibrary(library).Cards());
        Assert.True(active.Enabled);
        Assert.True(active.SupportsGpuSkinning);
        Assert.False(active.RequiresGpuSkinning);
    }

    [Fact]
    public void A_mixed_import_asks_once_and_names_only_the_mods_that_need_or_support_the_setting()
    {
        var plain = new LibraryEntry { Name = "plain" };
        Assert.Null(GpuSkinningRequest.ForImport(new[] { plain }, GpuSkinningState.Off));
        var request = GpuSkinningRequest.ForImport(new[]
        {
            plain, new LibraryEntry { Name = "coat", SupportsGpuSkinning = true },
            new LibraryEntry { Name = "boots", RequiresGpuSkinning = true },
            new LibraryEntry { Name = "hat", SupportsGpuSkinning = true },
        }, GpuSkinningState.Off)!;

        Assert.Equal("boots", Assert.Single(request.Required));
        Assert.Equal(new[] { "coat", "hat" }, request.Optional);
        Assert.Equal(App.Strings.GpuPromptOne("boots") + "\n\n"
            + App.Strings.GpuPromptOptionalMany(2, MainWindow.Quoted(request.Optional)), GpuSkinningPrompt.Describe(request));
    }

    [Theory]
    // the skinning pass's output is resized
    [InlineData("[TextureOverrideBody]\nhash = 1234abcd\noverride_vertex_count = 17249\n", true)]
    [InlineData("[TextureOverrideBody]\r\n  Override_Byte_Stride=40\r\n", true)]
    [InlineData("[TextureOverrideBody]\n; override_vertex_count = 17249\n", false)]
    // weights of the mod's own are bound
    [InlineData("[TextureOverrideBody]\nvb2 = ResourceBlend\n\n[ResourceBlend]\nfilename = blend.buf\n", true)]
    [InlineData("[TextureOverrideBody]\nvb2 = ref resourceblend ; the weights\n\n[ResourceBlend]\nfilename = blend.buf\n", true)]
    [InlineData("[TextureOverrideBody]\nvb2 = ResourceSomeoneElses\n", false)]
    // the mod runs a stream-output pass of its own
    [InlineData("[ResourceOut]\ntype = Buffer\nbind_flags = vertex_buffer stream_output\n", true)]
    [InlineData("[ResourceOut]\ntype = Buffer\nbind_flags = vertex_buffer\n", false)]
    [InlineData("[TextureOverrideBody]\nbind_flags = stream_output\n", false)]
    [InlineData("[CustomShaderSkin]\npost so0 = ResourceOut\n", true)]
    // an ordinary replacement
    [InlineData(PlainIni, false)]
    [InlineData("", false)]
    public void The_ini_text_shows_the_need_in_three_ways(string ini, bool expected) =>
        Assert.Equal(expected, GpuSkinningNeed.InText(new[] { ini }));

    [Fact]
    public void The_weights_and_the_resource_they_name_can_sit_in_different_files()
    {
        string binds = "[TextureOverrideBody]\nvb2 = ResourceBlend\n";
        string defines = "[ResourceBlend]\nfilename = blend.buf\n";

        Assert.False(GpuSkinningNeed.InText(new[] { binds }));
        Assert.True(GpuSkinningNeed.InText(new[] { binds, defines }));
    }

    [Fact]
    public void Only_ini_files_the_host_loads_are_read()
    {
        using var t = new TempDir();
        string skipped = ModWith(t, "jacket", null,
            ("mod.ini", PlainIni), ("DISABLED_variant/variant.ini", ResizingIni), ("DISABLEDextra.ini", ResizingIni));
        string nested = ModWith(t, "coat", null, ("mod.ini", PlainIni), ("parts/sleeves/sleeves.ini", ResizingIni));
        // a mod switched off carries the skipped stem on its own folder, and is read all the same
        string off = ModWith(t, "DISABLED_scarf", null, ("mod.ini", ResizingIni));

        Assert.False(GpuSkinningNeed.InFolder(skipped));
        Assert.True(GpuSkinningNeed.InFolder(nested));
        Assert.True(GpuSkinningNeed.InFolder(off));
        Assert.False(GpuSkinningNeed.InFolder(t.At("Mods/absent")));
    }

    [Fact]
    public void An_ini_that_changes_is_read_again()
    {
        using var t = new TempDir();
        string dir = ModWith(t, "jacket", null, ("mod.ini", PlainIni));
        Assert.False(GpuSkinningNeed.InFolder(dir));

        File.WriteAllText(Path.Combine(dir, "mod.ini"), ResizingIni);

        Assert.True(GpuSkinningNeed.InFolder(dir));
    }
}
