using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using EpiphyllumModLoader.Core.Migoto;
using EpiphyllumModLoader.Core.Tests.Support;
using Xunit;

namespace EpiphyllumModLoader.Core.Tests;

/// <summary>
/// Telling a 3DMigoto DLL from anything else named <c>d3d11.dll</c>. The recognised case is the DLL the app
/// ships; the refusals are the Microsoft compiler DLL beside it, which is a real 64-bit DLL of another
/// lineage, and files written here.
/// </summary>
public class MigotoDllTests
{
    private static string Host(string file) => Path.Combine(CatalogTests.RepoRoot(), "host", file);

    /// <summary>The smallest file the header reader accepts: a DOS stub pointing at a PE header with no
    /// sections and no exports.</summary>
    private static byte[] BarePe(ushort machine, ushort magic)
    {
        byte[] d = new byte[0x200];
        d[0] = (byte)'M'; d[1] = (byte)'Z';
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(0x3c), 0x40);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(0x40), 0x00004550);
        BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(0x44), machine);
        BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(0x54), 0xF0);    // optional header size
        BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(0x58), magic);
        return d;
    }

    [Fact]
    public void The_shipped_dll_is_recognised_and_names_its_build()
    {
        var verdict = MigotoDll.Identify(Host("d3d11.dll"));

        Assert.Null(verdict.Problem);
        Assert.Contains("3Dmigoto", verdict.Build!.Value.Name, StringComparison.OrdinalIgnoreCase);
        Assert.NotEqual("", verdict.Build.Value.Version);
        Assert.Equal(verdict.Build, MigotoDll.Installed(Path.Combine(CatalogTests.RepoRoot(), "host")));
    }

    [Fact]
    public void A_64_bit_dll_of_another_lineage_is_refused()
    {
        var verdict = MigotoDll.Identify(Host("d3dcompiler_47.dll"));

        Assert.Null(verdict.Build);
        Assert.Equal(CoreStrings.HostDllNotMigoto, verdict.Problem);
    }

    [Fact]
    public void A_file_that_is_not_a_dll_is_refused()
    {
        using var t = new TempDir();
        string file = t.At("d3d11.dll");
        File.WriteAllText(file, "[Loader]\ntarget = GF2_Exilium.exe\n");

        Assert.Equal(CoreStrings.HostDllNotPe, MigotoDll.Identify(file).Problem);
        Assert.Equal(CoreStrings.HostDllNotPe, MigotoDll.Identify(t.At("absent.dll")).Problem);
    }

    [Fact]
    public void A_32_bit_dll_is_refused()
    {
        using var t = new TempDir();
        string file = t.At("d3d11.dll");
        File.WriteAllBytes(file, BarePe(machine: 0x014c, magic: 0x10b));

        Assert.Equal(CoreStrings.HostDllNot64, MigotoDll.Identify(file).Problem);
    }

    [Fact]
    public void The_header_reader_finds_the_loaders_hook_among_the_exports()
    {
        var shipped = PeImage.Read(File.ReadAllBytes(Host("d3d11.dll")))!;
        var compiler = PeImage.Read(File.ReadAllBytes(Host("d3dcompiler_47.dll")))!;

        Assert.True(shipped.IsX64);
        Assert.Contains("CBTProc", shipped.Exports);
        Assert.True(compiler.IsX64);
        Assert.DoesNotContain("CBTProc", compiler.Exports);
        Assert.NotEmpty(compiler.Exports);
    }

    [Fact]
    public void The_header_reader_lists_the_dlls_a_dll_imports()
    {
        var reader = new DllReader();

        var shipped = reader.Imports(Host("d3d11.dll"));
        var compiler = reader.Imports(Host("d3dcompiler_47.dll"));

        Assert.Contains("D3DCOMPILER_47.dll", shipped, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("KERNEL32.dll", shipped, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("KERNEL32.dll", compiler, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("D3DCOMPILER_47.dll", compiler, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(shipped.Count, shipped.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Empty(reader.Imports(Host("d3dx.ini")));
        Assert.Empty(reader.Imports(Host("absent.dll")));
    }

    [Fact]
    public void The_shipped_compiler_is_microsofts_and_the_3dmigoto_dll_is_not()
    {
        var reader = new DllReader();

        Assert.True(reader.IsMicrosofts(Host("d3dcompiler_47.dll")));
        Assert.False(reader.IsMicrosofts(Host("d3d11.dll")));
        Assert.False(reader.IsMicrosofts(Host("d3dx.ini")));
        Assert.False(reader.IsMicrosofts(Host("absent.dll")));
    }

    [Fact]
    public void Windows_has_its_own_dlls_api_sets_and_what_sits_in_the_game_folder()
    {
        using var t = new TempDir();
        File.WriteAllText(t.At("beside_the_game.dll"), "x");

        Assert.True(new DllReader().WindowsHas("KERNEL32.dll"));
        Assert.True(new DllReader().WindowsHas("api-ms-win-core-synch-l1-2-0.dll"));
        Assert.False(new DllReader().WindowsHas("no_such_library_here.dll"));
        Assert.False(new DllReader().WindowsHas("beside_the_game.dll"));
        Assert.True(new DllReader(t.Root).WindowsHas("beside_the_game.dll"));
    }

    [Fact]
    public void A_truncated_or_crafted_header_reads_as_not_a_dll()
    {
        byte[] whole = BarePe(machine: 0x8664, magic: 0x20b);
        Assert.NotNull(PeImage.Read(whole));
        Assert.Null(PeImage.Read(whole.AsSpan(0, 0x50)));

        // a header address past the end of the file
        byte[] far = (byte[])whole.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(far.AsSpan(0x3c), 0x7FFFFFF0);
        Assert.Null(PeImage.Read(far));
        Assert.Null(PeImage.Read(ReadOnlySpan<byte>.Empty));
    }
}
