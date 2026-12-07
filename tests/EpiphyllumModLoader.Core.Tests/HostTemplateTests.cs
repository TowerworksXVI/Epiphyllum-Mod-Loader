using System;
using System.IO;
using System.Linq;
using System.Text;
using EpiphyllumModLoader.Core.Migoto;
using Xunit;

namespace EpiphyllumModLoader.Core.Tests;

/// <summary>The ini a host update installs: the app's own, or a package's with the app's sections over it.</summary>
public class HostTemplateTests
{
    private const string Theirs =
        "; A fork's configuration\r\n" +
        "\r\n" +
        ";-----------------\r\n" +
        "; Loader settings\r\n" +
        "[Loader]\r\n" +
        "target = Game.exe\r\n" +
        "loader = Another Launcher.exe\r\n" +
        "module = d3d12.dll\r\n" +
        "launch = Game.exe\r\n" +
        "\r\n" +
        "; fork defaults\r\n" +
        "[System]\r\n" +
        "check_foreground_window = 0\r\n" +
        "\r\n" +
        "[Hunting]\r\n" +
        "show_original = VK_F9\r\n" +
        "\r\n" +
        "[loader]\r\n" +
        "delay = 20\r\n";

    private static string Shipped() => Encoding.Latin1.GetString(HostTemplate.OwnIni());

    private static string Layered() => HostTemplate.Layer(Theirs, Shipped(), "FORK-PACKAGE.zip");

    private static string[] Headers(string ini) =>
        ini.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith('[')).ToArray();

    [Fact]
    public void The_ini_inside_the_app_is_the_one_shipped_beside_the_loader()
    {
        string beside = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "host", "d3dx.ini"));

        Assert.Equal(beside.Replace("\r\n", "\n"), Encoding.UTF8.GetString(HostTemplate.OwnIni()).Replace("\r\n", "\n"));
        Assert.Equal(
            new[] { "Loader", "Include", "Hunting", "Logging", "ShaderRegexCharacterDraws",
                "CommandListCheckOverrides", "Constants", "Present", "KeyToggleMods", "KeyHelp", "ResourceHelp",
                "CustomShaderHelp" },
            HostTemplate.OwnSections());
    }

    [Fact]
    public void A_package_without_an_ini_gets_the_apps_own()
    {
        byte[] built = HostTemplate.Build(null, "PACKAGE.zip", HostSettings.Default);

        Assert.Equal(Shipped().Replace("\r\n", "\n"), Encoding.Latin1.GetString(built).Replace("\r\n", "\n"));
    }

    [Fact]
    public void The_apps_sections_replace_the_packages_and_the_rest_of_the_package_stays()
    {
        string layered = Layered();

        // the package's own section, with its comment, is untouched
        Assert.Contains("; fork defaults\r\n[System]\r\ncheck_foreground_window = 0\r\n", layered);
        // every line of a replaced section is gone, the comment directly above its header included
        Assert.DoesNotContain("Game.exe", layered);
        Assert.DoesNotContain("Another Launcher", layered);
        Assert.DoesNotContain("d3d12.dll", layered);
        Assert.DoesNotContain("; Loader settings", layered);
        Assert.DoesNotContain("show_original", layered);
        Assert.DoesNotContain("delay = 20", layered);
        Assert.Contains("target = GF2_Exilium.exe", layered);
        Assert.Contains("reload_config = no_modifiers VK_F10", layered);
        // a comment set apart from any header belongs to the file, not to a section
        Assert.Contains("; A fork's configuration", layered);
    }

    [Theory]
    [InlineData("[Loader]\ntarget = Game.exe\n", true)]
    [InlineData("[loader]\nMODULE = D3D11.DLL\n", true)]
    [InlineData("[Loader]\nmodule = \"C:\\Tools\\d3d11.dll\"\n", true)]
    [InlineData("[Loader]\n; module = d3d12.dll\n", true)]
    [InlineData("[System]\nmodule = d3d12.dll\n", true)]
    [InlineData("[Loader]\ntarget = Game.exe\nmodule = d3d12.dll\n", false)]
    public void A_packages_ini_is_for_the_dll_its_loader_section_names(string ini, bool forThisDll) =>
        Assert.Equal(forThisDll, HostTemplate.Configures(ini, "d3d11.dll"));

    [Fact]
    public void An_ini_written_for_another_dll_is_set_aside_for_the_apps_own()
    {
        byte[] package = Encoding.UTF8.GetBytes("[Loader]\nmodule = d3d12.dll\n\n[DX12Gates]\nx = 1\n");

        byte[] built = HostTemplate.Build(package, "P.zip", HostSettings.Default);

        Assert.Equal(Shipped().Replace("\r\n", "\n"), Encoding.Latin1.GetString(built).Replace("\r\n", "\n"));
    }

    [Fact]
    public void Each_section_appears_once_in_the_packages_order_then_the_apps_own_extras()
    {
        Assert.Equal(
            new[] { "[Loader]", "[System]", "[Hunting]", "[Include]", "[Logging]", "[ShaderRegexCharacterDraws]",
                "[CommandListCheckOverrides]", "[Constants]", "[Present]", "[KeyToggleMods]", "[KeyHelp]",
                "[ResourceHelp]", "[CustomShaderHelp]" },
            Headers(Layered()));
    }

    [Fact]
    public void The_layered_ini_keeps_the_packages_line_endings_and_says_what_was_done()
    {
        string layered = Layered();

        Assert.DoesNotContain("\n", layered.Replace("\r\n", ""));
        Assert.StartsWith("; Epiphyllum Mod Loader built this file from the d3dx.ini in FORK-PACKAGE.zip.\r\n", layered);
        Assert.EndsWith("post ps-t100 = null\r\n", layered);
    }

    [Fact]
    public void The_layered_ini_hooks_textures_and_leaves_starting_the_game_to_the_app()
    {
        string layered = Layered();
        var facts = MigotoIni.Parse(@"C:\host\d3dx.ini", path => path == @"C:\host\d3dx.ini" ? layered : null);

        Assert.True(facts.HasTextureHook);
        Assert.False(facts.StartsTheGame);   // the package's launch= went with its [Loader]
    }

    [Fact]
    public void The_app_owned_keys_are_written_into_the_built_ini()
    {
        var settings = new HostSettings { HuntingHud = true, ShowWarnings = false, OverlayInfo = false };

        string built = Encoding.Latin1.GetString(HostTemplate.Build(Encoding.UTF8.GetBytes(Theirs), "P.zip", settings));

        Assert.Contains("\r\nhunting = 1\r\n", built);
        Assert.Contains("\r\nshow_warnings = 0\r\n", built);
        Assert.Contains("\r\nverbose_overlay = 0\r\n", built);
    }

    [Fact]
    public void Bytes_the_app_cannot_read_as_text_pass_through_unchanged()
    {
        // a byte-order mark, and a comment in a legacy code page that is not valid UTF-8
        byte[] legacy = { 0x3B, 0x20, 0xC4, 0xE3, 0xBA, 0xC3, 0x0D, 0x0A };
        byte[] package = [.. Encoding.UTF8.Preamble, .. legacy, .. Encoding.ASCII.GetBytes("[System]\r\nx = 1\r\n")];

        byte[] built = HostTemplate.Build(package, "P.zip", HostSettings.Default);

        Assert.True(built.AsSpan().StartsWith(Encoding.UTF8.Preamble));
        Assert.True(built.AsSpan().IndexOf(legacy) > 0);
        Assert.Contains("[System]\r\nx = 1\r\n", Encoding.Latin1.GetString(built));
    }

    [Fact]
    public void A_utf16_package_ini_is_read_and_written_as_utf8()
    {
        byte[] package = [0xFF, 0xFE, .. Encoding.Unicode.GetBytes("[System]\r\nx = 1\r\n")];

        string built = Encoding.UTF8.GetString(HostTemplate.Build(package, "P.zip", HostSettings.Default));

        Assert.Contains("[System]\r\nx = 1\r\n", built);
        Assert.Contains("target = GF2_Exilium.exe", built);
    }
}
