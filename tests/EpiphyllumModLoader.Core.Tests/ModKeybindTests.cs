using System;
using System.IO;
using System.Linq;
using System.Text;
using Avalonia.Input;
using EpiphyllumModLoader.App;
using EpiphyllumModLoader.App.Views;
using EpiphyllumModLoader.App.ViewModels;
using EpiphyllumModLoader.Core.Library;
using EpiphyllumModLoader.Core.Tests.Support;
using Xunit;

namespace EpiphyllumModLoader.Core.Tests;

public class ModKeybindTests
{
    private static void Write(TempDir temp, string relative, string contents)
    {
        string path = temp.At(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, contents);
    }

    private static ModKeybinds Details(TempDir temp, string key = "First", string? hostIni = null)
    {
        var entries = new ModLibrary(temp.Root).Cards();
        return ModKeybinds.Read(entries.Single(entry => entry.Key == key), entries, hostIni: hostIni);
    }

    private static readonly string BundledIni = Path.Combine(AppContext.BaseDirectory, "host", "d3dx.ini");

    [Fact]
    public void Alternates_and_reverse_cycles_come_from_enabled_ini_sections_only()
    {
        using var temp = new TempDir();
        Write(temp, "First/mod.ini", "[Constants]");
        Write(temp, "First/maps/keys.ini", """
            [Constants]
            key = F1
            [KeyHat]
            ;key = F2
            Key = VK_F3
            KEY = F4 ; alternate
            back = SHIFT F3
            type = Cycle
            [KeyCape]
            key = F5
            back = F6
            type = hold
            [Present]
            key = F7
            """);
        Write(temp, "First/disabledOther/keys.ini", "[Key]\nkey = J");
        Write(temp, "First/maps/DISABLEDextra.ini", "[Key]\nkey = O");
        Write(temp, "First/maps/note.txt", "[Key]\nkey = P");
        var result = Details(temp);
        Assert.False(result.Incomplete);
        Assert.Equal(new[] { "F3", "F4", "Shift + F3", "F5" }, result.Rows.Select(row => row.Keys));
        Assert.Equal(new[] { KeyAction.Cycle, KeyAction.Cycle, KeyAction.Previous, KeyAction.Hold },
            result.Rows.Select(row => row.Action));
    }

    [Fact]
    public void Conflicts_follow_folder_switches_and_name_the_other_mod_once()
    {
        using var temp = new TempDir();
        Write(temp, "First/mod.ini", "[KeyOne]\nkey = no_modifiers 8\nkey = no_modifiers 8");
        Write(temp, "Second/mod.ini", "[KeyOne]\nkey = 8\n[KeyTwo]\nkey = 0x38");
        Write(temp, "Second/gf2mod.json", """{"name":"Winter coat","requires_gpu_skinning":false}""");
        Write(temp, "DISABLED_Third/mod.ini", "[KeyOne]\nkey = 8");
        var row = new KeybindRow(Assert.Single(Details(temp).Rows));
        Assert.Equal("8", row.Keys);
        Assert.True(row.IsShared);
        Assert.Equal("Winter coat", Assert.Single(row.Binding.SharedWith));
        Assert.Empty(Assert.Single(Details(temp, "Third").Rows).SharedWith);
        Directory.Move(temp.At("Second"), temp.At("DISABLED_Second"));
        Assert.False(new KeybindRow(Assert.Single(Details(temp).Rows)).IsShared);
    }

    [Theory]
    [InlineData("no_modifiers H", "CTRL H", false)]
    [InlineData("H", "CTRL H", true)]
    [InlineData("Ctrl SHIFT VK_OEM_6", "shift VK_CONTROL ]", true)]
    [InlineData("NO_CTRL F6", "LCTRL F6", false)]
    [InlineData("ALT F1", "CTRL F1", false)]
    [InlineData("CTRL VK_F10", "LCTRL 0x79", true)]
    [InlineData("NO_MODIFIERS NUMPAD8", "8", false)]
    public void Shared_shortcuts_respect_modifiers_and_key_aliases(string first, string second, bool shared)
    {
        using var temp = new TempDir();
        Write(temp, "First/mod.ini", "[Key]\nkey = " + first);
        Write(temp, "Second/mod.ini", "[Key]\nkey = " + second);
        Assert.Equal(shared, Assert.Single(Details(temp).Rows).SharedWith.Count > 0);
    }

    [Fact]
    public void Import_metadata_labels_only_bindings_that_are_still_present()
    {
        using var temp = new TempDir();
        Write(temp, "First/mod.ini", "[KeyA]\nkey = no_modifiers 7\n[KeyB]\nkey = ctrl h\n[KeyC]\nkey = I\nkey = P");
        Write(temp, "First/repair.json", """
            {"toggle_key":"7","changes":[{"key_groups":[{"key":"CTRL H",
             "states":[{"shortcut":"I","state":0},{"shortcut":"P","state":1,"state_label":"Coat"},{"shortcut":"O"}]}]}]}
            """);
        var rows = Details(temp).Rows;
        Assert.Equal(new[] { KeyAction.ToggleMod, KeyAction.Cycle, KeyAction.SelectState, KeyAction.SelectState },
            rows.Select(row => row.Action));
        Assert.Equal(1, rows[2].StateNumber);
        Assert.Equal("Coat", new KeybindRow(rows[3]).Action);
        Write(temp, "First/repair.json", "{");
        Assert.All(Details(temp).Rows, row => Assert.Equal(KeyAction.Unknown, row.Action));
        Write(temp, "First/mod.ini", "[TextureOverride]\nhash = 11112222");
        Assert.Empty(Details(temp).Rows);
    }

    [Theory]
    [InlineData(Key.OemCloseBrackets, KeyModifiers.Control | KeyModifiers.Shift, "CTRL SHIFT VK_OEM_6")]
    [InlineData(Key.D8, KeyModifiers.None, "8")]
    [InlineData(Key.NumPad6, KeyModifiers.Alt, "ALT NUMPAD6")]
    [InlineData(Key.F12, KeyModifiers.None, "F12")]
    [InlineData(Key.LeftCtrl, KeyModifiers.Control, null)]
    [InlineData(Key.T, KeyModifiers.Meta, null)]
    public void Capture_uses_host_tokens(Key key, KeyModifiers mods, string? expected) =>
        Assert.Equal(expected, KeybindWindow.Capture(key, mods));

    [Theory]
    [InlineData("utf-8")]
    [InlineData("utf-16")]
    [InlineData("iso-8859-1")]
    public void Change_replaces_only_the_selected_reverse_key_and_preserves_the_file(string name)
    {
        using var temp = new TempDir();
        Write(temp, "DISABLED_First/mod.ini", "[Constants]");
        string path = temp.At("DISABLED_First/nested/keys.ini");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        const string ini = "; café\r\n[KeyCycle]\n  key = A\r\n  key = B\n\tBACK =  CTRL Q\t ; earlier\r\ntype=cycle";
        var encoding = Encoding.GetEncoding(name);
        File.WriteAllText(path, ini, encoding);
        var scan = Details(temp);
        Assert.True(scan.TryChange(scan.Rows[2], "F8"));
        Assert.Equal(encoding.GetPreamble().Concat(encoding.GetBytes(ini.Replace("CTRL Q", "no_modifiers F8"))),
            File.ReadAllBytes(path));
        Assert.Equal(KeyAction.Previous, Details(temp).Rows[2].Action);
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!));
    }

    [Fact]
    public void Changing_the_trigger_keeps_its_action_and_refreshes_sharing()
    {
        using var temp = new TempDir();
        const string ini = "[Key_zz_key_8]\nkey = no_modifiers 8\nrun = CommandListKey_zz_key_8\n[Key_zz_key_ctrl_h]\nkey = CTRL H";
        const string metadata = """{"toggle_key":"8","changes":[{"key_groups":[{"key":"CTRL H"}]}]}""";
        Write(temp, "First/mod.ini", ini);
        Write(temp, "First/repair.json", metadata);
        Write(temp, "Second/mod.ini", "[Key]\nkey = SHIFT VK_OEM_6");
        var scan = Details(temp);
        var row = scan.Rows[0];
        Assert.True(scan.Preview(row, "CTRL H")!.InUse);
        Assert.False(scan.TryChange(row, "CTRL H"));
        Assert.False(scan.TryChange(row, "8"));
        Assert.False(scan.TryChange(row, "A\nrun = other"));
        Assert.Equal("Second", Assert.Single(scan.Preview(row, "SHIFT VK_OEM_6")!.SharedWith));
        Assert.True(scan.TryChange(row, "SHIFT VK_OEM_6"));
        var changed = Details(temp).Rows[0];
        Assert.Equal("Shift + ]", changed.Keys);
        Assert.Equal(KeyAction.ToggleMod, changed.Action);
        Assert.Equal("Second", Assert.Single(changed.SharedWith));
        Assert.Equal(ini.Replace("no_modifiers 8", "SHIFT VK_OEM_6"), File.ReadAllText(temp.At("First/mod.ini")));
        Assert.Equal(metadata, File.ReadAllText(temp.At("First/repair.json")));
    }

    [Fact]
    public void Stale_repeated_and_conditional_keys_are_left_alone()
    {
        using var temp = new TempDir();
        const string ini = "[KeyOne]\nkey = F3\nkey = NO_CTRL F4\nkey = G\n[KeyTwo]\nkey = F3";
        Write(temp, "First/mod.ini", ini);
        var scan = Details(temp);
        Assert.False(scan.Rows[0].CanChange);
        Assert.False(scan.Rows[1].CanChange);
        Assert.True(scan.Rows[2].CanChange);
        Write(temp, "First/mod.ini", ini + "\n; external change");
        Assert.False(scan.TryChange(scan.Rows[2], "H"));
        Assert.Equal(ini + "\n; external change", File.ReadAllText(temp.At("First/mod.ini")));
    }

    [Fact]
    public void Literal_semicolon_and_trailing_comments_survive_targeted_edits()
    {
        using var temp = new TempDir();
        const string ini = "[KeyA]\nkey = CTRL ; ; punctuation\nkey = F3; alternate\nkey = F4 ;";
        Write(temp, "First/mod.ini", ini);
        var scan = Details(temp);
        Assert.Equal(new[] { "Ctrl + ;", "F3", "F4" }, scan.Rows.Select(row => row.Keys));
        Assert.True(scan.TryChange(scan.Rows[0], "ALT B"));
        Assert.Equal(ini.Replace("CTRL ;", "ALT B"), File.ReadAllText(temp.At("First/mod.ini")));
    }

    [Fact]
    public void Keys_of_the_bundled_configuration_mark_a_mod_key_and_warn_on_a_new_one()
    {
        using var temp = new TempDir();
        const string ini = "[KeyA]\nkey = no_modifiers F10\n[KeyB]\nkey = CTRL F10\n[KeyC]\nkey = NUMPAD1\n"
            + "[KeyD]\nkey = F6\n[KeyE]\nkey = no_modifiers H\n[KeyF]\nkey = F8\n[KeyG]\nkey = no_modifiers 6";
        Write(temp, "First/mod.ini", ini);
        Write(temp, "DISABLED_Off/mod.ini", ini);
        var scan = Details(temp, hostIni: BundledIni);
        // Reload, a hunting key, all mods on or off and the frame dump are the app's. Ctrl+F10 is not,
        // and neither is 6: the configuration sets a repeat rate of 6, which is a value.
        Assert.Equal(new[] { true, false, true, true, false, true, false }, scan.Rows.Select(row => row.UsedByApp));
        Assert.All(Details(temp, "Off", BundledIni).Rows, row => Assert.False(row.UsedByApp));
        Assert.All(Details(temp).Rows, row => Assert.False(row.UsedByApp));

        var shown = new KeybindRow(scan.Rows[0]);
        Assert.True(shown.IsShared);
        Assert.Equal(Strings.KeybindSharedApp, shown.SharedWith);

        var free = scan.Rows[4];
        foreach (string taken in new[] { "F1", "NUMPAD0", "MULTIPLY", "F10" })
            Assert.True(scan.Preview(free, taken)!.UsedByApp, taken);
        foreach (string open in new[] { "SHIFT F1", "J", "CTRL NUMPAD0" })
            Assert.False(scan.Preview(free, open)!.UsedByApp, open);
        // The app's keys warn. They do not refuse the change.
        Assert.False(scan.Preview(free, "F1")!.InUse);
        Assert.True(scan.TryChange(free, "F1"));
        Assert.True(Details(temp, hostIni: BundledIni).Rows[4].UsedByApp);
    }

    [Fact]
    public void A_missing_host_configuration_binds_nothing()
    {
        using var temp = new TempDir();
        Write(temp, "First/mod.ini", "[KeyA]\nkey = F10");
        var scan = Details(temp, hostIni: temp.At("nowhere/d3dx.ini"));
        Assert.False(Assert.Single(scan.Rows).UsedByApp);
        Assert.False(scan.Incomplete);
    }
}
