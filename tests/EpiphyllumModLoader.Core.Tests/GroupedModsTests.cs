using System;
using System.IO;
using System.Linq;
using EpiphyllumModLoader.Core.Library;
using EpiphyllumModLoader.Core.Tests.Support;
using Xunit;

namespace EpiphyllumModLoader.Core.Tests;

/// <summary>
/// Mods sorted into folders of the user's own. The first folder down that holds an ini or a json is the mod,
/// and switching, deleting or replacing one leaves the others in its grouping folder as they were.
/// </summary>
public class GroupedModsTests
{
    private static ModLibrary Library(TempDir t, params string[] files)
    {
        string mods = t.At("3dmigoto/Mods");
        Directory.CreateDirectory(mods);
        foreach (string file in files) Write(mods, file);
        return new ModLibrary(mods);
    }

    private static void Write(string root, string file, string text = "[TextureOverride]")
    {
        string path = Path.Combine(root, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    /// <summary>Every card as "key on" or "key off", in key order.</summary>
    private static string[] States(ModLibrary lib) =>
        lib.Cards().OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => $"{c.Key} {(c.Enabled ? "on" : "off")}").ToArray();

    private static bool Has(ModLibrary lib, string folder) => Directory.Exists(Path.Combine(lib.ModsDir, folder));

    // ---- which folders are mods ------------------------------------------------

    [Fact]
    public void A_mod_in_a_grouping_folder_is_listed_by_its_path_and_the_grouping_folder_is_not()
    {
        using var t = new TempDir();
        var lib = Library(t, "Winter/One/mod.ini", "Winter/Deep/Two/gf2mod.json", "Plain/mod.ini");

        Assert.Equal(new[] { "Plain on", "Winter/Deep/Two on", "Winter/One on" }, States(lib));
        Assert.Equal("Winter/One", lib.Cards().Single(c => c.Key == "Winter/One").Name);
    }

    [Fact]
    public void A_grouped_mod_with_a_name_of_its_own_keeps_it()
    {
        using var t = new TempDir();
        var lib = Library(t, "Winter/One/mod.ini");
        Write(lib.ModsDir, "Winter/One/gf2mod.json", """{"name":"Warm Jacket"}""");

        Assert.Equal("Warm Jacket", Assert.Single(lib.Cards()).Name);
    }

    [Fact]
    public void Folders_inside_a_mod_belong_to_it()
    {
        using var t = new TempDir();
        var lib = Library(t, "Jacket/mod.ini", "Jacket/red/red.ini", "Jacket/blue/blue.ini");

        Assert.Equal(new[] { "Jacket on" }, States(lib));
    }

    [Fact]
    public void A_folder_icon_does_not_make_a_grouping_folder_a_mod()
    {
        using var t = new TempDir();
        var lib = Library(t, "Winter/desktop.ini", "Winter/One/mod.ini", "Empty/desktop.ini");

        Assert.Equal(new[] { "Winter/One on" }, States(lib));
    }

    [Fact]
    public void A_folder_with_files_but_no_mod_in_it_is_still_listed()
    {
        using var t = new TempDir();
        var lib = Library(t, "Textures/skin/body.dds");

        Assert.Equal(new[] { "Textures on" }, States(lib));
    }

    // ---- switching -------------------------------------------------------------

    [Fact]
    public void Switching_a_grouped_mod_renames_only_its_own_folder()
    {
        using var t = new TempDir();
        var lib = Library(t, "Winter/One/mod.ini", "Winter/Two/mod.ini");

        Assert.True(lib.SetEnabled("Winter/One", false).Ok);
        Assert.True(Has(lib, "Winter/DISABLED_One"));
        Assert.Equal(new[] { "Winter/One off", "Winter/Two on" }, States(lib));

        Assert.True(lib.SetEnabled("Winter/One", true).Ok);
        Assert.True(Has(lib, "Winter/One"));
        Assert.Equal(new[] { "Winter/One on", "Winter/Two on" }, States(lib));
    }

    [Fact]
    public void Turning_on_a_mod_in_an_off_grouping_folder_leaves_the_others_off()
    {
        using var t = new TempDir();
        var lib = Library(t, "DISABLED_Winter/One/mod.ini", "DISABLED_Winter/Two/mod.ini",
            "DISABLED_Winter/DISABLED_Sub/Three/mod.ini", "DISABLED_Winter/DISABLED_Four/mod.ini",
            "DISABLED_Other/mod.ini");
        var expected = new[] { "Other off", "Winter/Four off", "Winter/One off", "Winter/Sub/Three off", "Winter/Two off" };
        Assert.Equal(expected, States(lib));

        Assert.True(lib.SetEnabled("Winter/One", true).Ok);

        Assert.Equal(expected.Select(s => s.Replace("One off", "One on")), States(lib));
        Assert.True(Has(lib, "Winter/One"));
        Assert.True(Has(lib, "Winter/DISABLED_Sub/Three"));   // already kept off by its own folder

        Assert.True(lib.SetEnabled("Winter/Sub/Three", true).Ok);
        Assert.True(Has(lib, "Winter/Sub/Three"));
        Assert.Equal(new[] { "Other off", "Winter/Four off", "Winter/One on", "Winter/Sub/Three on", "Winter/Two off" }, States(lib));
    }

    [Fact]
    public void A_folder_name_already_taken_refuses_the_switch_before_anything_is_renamed()
    {
        using var t = new TempDir();
        var lib = Library(t, "DISABLED_Winter/One/mod.ini", "DISABLED_Winter/Two/mod.ini", "Winter/Three/mod.ini");
        var before = States(lib);

        var r = lib.SetEnabled("Winter/One", true);

        Assert.Equal(ModLibrary.ToggleOutcome.RenameFailed, r.Outcome);
        Assert.Contains("'Winter'", r.Detail!);
        Assert.Equal(before, States(lib));
        Assert.True(Has(lib, "DISABLED_Winter/Two"));
    }

    [Fact]
    public void The_same_grouped_mod_in_an_on_and_an_off_folder_is_a_duplicate()
    {
        using var t = new TempDir();
        var lib = Library(t, "DISABLED_Winter/One/mod.ini", "Winter/One/mod.ini");

        Assert.Equal(LibraryStatus.Duplicate, Assert.Single(lib.Cards()).Status);
        Assert.Equal(ModLibrary.RemoveOutcome.Duplicate, lib.Remove("Winter/One").Outcome);
    }

    // ---- deleting --------------------------------------------------------------

    [Fact]
    public void Deleting_a_grouped_mod_leaves_the_others_and_an_emptied_grouping_folder_is_not_listed()
    {
        using var t = new TempDir();
        var lib = Library(t, "Winter/One/mod.ini", "Winter/Two/mod.ini");

        Assert.True(lib.Remove("Winter/One").Ok);
        Assert.Equal(new[] { "Winter/Two on" }, States(lib));

        Assert.True(lib.Remove("Winter/Two").Ok);
        Assert.Empty(lib.Cards());
    }

    // ---- adding ----------------------------------------------------------------

    [Fact]
    public void A_dropped_folder_of_mods_lands_as_its_mods_all_off()
    {
        using var t = new TempDir();
        var lib = Library(t);
        Write(t.At("in"), "Winter/One/mod.ini");
        Write(t.At("in"), "Winter/Two/mod.ini");

        var o = new ModImporter(lib.ModsDir).Import(t.At("in/Winter"));

        Assert.True(o.Accepted);
        Assert.Equal(new[] { "Winter/One", "Winter/Two" }, o.Landed.Select(m => m.Key).Order());
        Assert.Equal(new[] { "Winter/One off", "Winter/Two off" }, States(lib));
    }

    [Fact]
    public void A_grouping_folder_is_never_replaced_by_one_missing_a_mod_it_holds()
    {
        using var t = new TempDir();
        var lib = Library(t, "Winter/One/mod.ini", "Winter/Two/mod.ini");
        Write(t.At("in"), "Winter/One/mod.ini");
        Write(t.At("in"), "Winter/Three/mod.ini");
        Write(t.At("flat"), "Winter/mod.ini");
        var importer = new ModImporter(lib.ModsDir);

        foreach (string source in new[] { "in/Winter", "flat/Winter" })
        {
            var o = importer.Import(t.At(source), replace: true);
            Assert.False(o.Accepted);
            Assert.False(o.NameTaken);
        }
        Assert.Equal(new[] { "Winter/One on", "Winter/Two on" }, States(lib));
    }

    [Fact]
    public void Replacing_a_grouping_folder_keeps_each_mods_state_and_a_new_mod_is_off()
    {
        using var t = new TempDir();
        var lib = Library(t, "Winter/One/mod.ini", "Winter/DISABLED_Two/mod.ini");
        foreach (string name in new[] { "One", "Two", "Three" }) Write(t.At("in"), $"Winter/{name}/mod.ini", "[New]");
        var importer = new ModImporter(lib.ModsDir);

        Assert.True(importer.Import(t.At("in/Winter")).NameTaken);
        var o = importer.Import(t.At("in/Winter"), replace: true);

        Assert.True(o.Replaced);
        Assert.Equal(new[] { "Winter/One on", "Winter/Three off", "Winter/Two off" }, States(lib));
        Assert.Equal("[New]", File.ReadAllText(Path.Combine(lib.ModsDir, "Winter/One/mod.ini")));
    }

    [Fact]
    public void An_emptied_grouping_folder_does_not_hold_its_name_and_the_added_mod_lands_off()
    {
        using var t = new TempDir();
        var lib = Library(t);
        Directory.CreateDirectory(Path.Combine(lib.ModsDir, "Winter"));
        Write(t.At("in"), "Winter/mod.ini");

        var o = new ModImporter(lib.ModsDir).Import(t.At("in/Winter"));

        Assert.True(o.Accepted);
        Assert.False(o.Replaced);
        Assert.Equal(new[] { "Winter off" }, States(lib));
        Assert.True(lib.SetEnabled("Winter", true).Ok);
    }

    [Fact]
    public void A_folder_with_no_usable_files_is_refused()
    {
        using var t = new TempDir();
        var lib = Library(t);
        Write(t.At("in"), "Tool/setup.exe");

        var o = new ModImporter(lib.ModsDir).Import(t.At("in/Tool"));

        Assert.False(o.Accepted);
        Assert.Equal(CoreStrings.ImportNoFiles, Assert.Single(o.Issues));
        Assert.Empty(Directory.GetDirectories(lib.ModsDir));
    }
}
