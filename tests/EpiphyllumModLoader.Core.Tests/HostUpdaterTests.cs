using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using EpiphyllumModLoader.Core.Migoto;
using EpiphyllumModLoader.Core.Tests.Support;
using Xunit;

namespace EpiphyllumModLoader.Core.Tests;

/// <summary>
/// A host update from end to end against a release that lives in a temp folder: which package it takes, what
/// it installs and what it leaves alone, and that a refusal or a failure leaves the host as it was. What is
/// read out of a DLL is stood in for by lines in the file's text, so no real DLL is needed; the real reads
/// have their own tests.
/// </summary>
public class HostUpdaterTests
{
    private const string Source = "https://github.com/someone/fork";
    private const string Api = "https://api.github.com/repos/someone/fork/releases/latest";
    private const string Marker = "MIGOTO:";

    /// <summary>A release served from memory: the API's answer, and each attached zip by its address.</summary>
    private sealed class FakeFetcher : IReleaseFetcher
    {
        private readonly Dictionary<string, byte[]> _files = new();
        private readonly List<string> _assets = new();
        public HttpStatusCode? ApiError { get; set; }
        public int Requests { get; private set; }

        public FakeFetcher Zip(string name, params (string Path, string Text)[] entries) =>
            Zip(name, sha256: null, entries);

        public FakeFetcher Zip(string name, string? sha256, params (string Path, string Text)[] entries)
        {
            using var memory = new MemoryStream();
            using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
                foreach (var (path, text) in entries)
                    using (var writer = new StreamWriter(zip.CreateEntry(path).Open(), new UTF8Encoding(false)))
                        writer.Write(text);
            byte[] bytes = memory.ToArray();
            string url = "https://github.com/someone/fork/releases/download/v2/" + name;
            _files[url] = bytes;
            string digest = sha256 ?? Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            _assets.Add($"{{\"name\":\"{name}\",\"size\":{bytes.Length},\"digest\":\"sha256:{digest}\"," +
                        $"\"browser_download_url\":\"{url}\"}}");
            return this;
        }

        public Task<string> GetTextAsync(string url, CancellationToken cancel)
        {
            Requests++;
            Assert.Equal(Api, url);
            if (ApiError is { } status) throw new ReleaseFetchException(status, "HTTP " + (int)status);
            return Task.FromResult($"{{\"tag_name\":\"v2\",\"assets\":[{string.Join(",", _assets)}]}}");
        }

        public Task DownloadAsync(string url, string file, long maxBytes, CancellationToken cancel)
        {
            Requests++;
            cancel.ThrowIfCancellationRequested();
            File.WriteAllBytes(file, _files[url]);
            return Task.CompletedTask;
        }
    }

    /// <summary>The stand-in DLL reader. A file whose first line starts with the marker is the build that
    /// line names; an <c>imports:</c> line lists what it imports; the word Microsoft anywhere makes it
    /// Microsoft's; and Windows has the DLLs in <see cref="Windows"/>.</summary>
    private sealed class FakeDlls : IDllReader
    {
        public HashSet<string> Windows { get; } = new(StringComparer.OrdinalIgnoreCase) { "KERNEL32.dll", "d3dcompiler_47.dll" };

        public DllVerdict Identify(string path)
        {
            string first = File.ReadAllText(path).Split('\n')[0];
            return first.StartsWith(Marker, StringComparison.Ordinal)
                ? new DllVerdict(new HostBuild(first[Marker.Length..], "2.0"), null)
                : new DllVerdict(null, CoreStrings.HostDllNotMigoto);
        }

        public IReadOnlyList<string> Imports(string path) =>
            File.ReadAllText(path).Split('\n').Where(l => l.StartsWith("imports: ", StringComparison.Ordinal))
                .SelectMany(l => l["imports: ".Length..].Split(", ")).ToList();

        public bool IsMicrosofts(string path) => File.Exists(path) && File.ReadAllText(path).Contains("Microsoft");

        public bool WindowsHas(string dllName) => Windows.Contains(dllName);
    }

    /// <summary>A stand-in 3DMigoto DLL's text: the build it is, and what it imports.</summary>
    private static string Build(string name, params string[] imports) => Lib(Marker + name, imports);

    /// <summary>Any stand-in DLL's text with its imports.</summary>
    private static string Lib(string text, params string[] imports) =>
        imports.Length == 0 ? text : text + "\nimports: " + string.Join(", ", imports);

    private const string Compiler = "d3dcompiler_47.dll";

    /// <summary>A host folder as an install has it, with an ini the user has edited and one mod.</summary>
    private static string MakeHost(TempDir t)
    {
        string host = t.At("3dmigoto");
        Directory.CreateDirectory(Path.Combine(host, "Mods", "jacket"));
        File.WriteAllText(Path.Combine(host, "3DMigoto Loader.exe"), "loader");
        File.WriteAllText(Path.Combine(host, "d3d11.dll"), Marker + "Old");
        File.WriteAllText(Path.Combine(host, Compiler), "Microsoft compiler 1");
        File.WriteAllText(Path.Combine(host, "d3dx.ini"), "; edited by hand\n[Loader]\ntarget = GF2_Exilium.exe\n");
        File.WriteAllText(Path.Combine(host, "d3dx_user.ini"), "$saved = 1");
        File.WriteAllText(Path.Combine(host, "Mods", "jacket", "mod.ini"), "[TextureOverrideJacket]");
        return host;
    }

    private static Task<HostUpdateResult> Run(string host, FakeFetcher fetcher, bool busy = false,
        CancellationToken cancel = default, string source = Source, FakeDlls? dlls = null) =>
        HostUpdater.RunAsync(source, host, HostSettings.Default, () => busy, fetcher, progress: null, cancel,
            dlls ?? new FakeDlls());

    /// <summary>Every file under a folder with its text, so "nothing changed" is one comparison.</summary>
    private static Dictionary<string, string> Snapshot(string dir) =>
        Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(dir, f), File.ReadAllText, StringComparer.OrdinalIgnoreCase);

    private static string Read(string host, string rel) => File.ReadAllText(Path.Combine(host, rel));

    // ---- what an update installs ---------------------------------------------------------------

    [Fact]
    public async Task An_update_installs_the_dll_and_what_it_imports_and_leaves_what_is_the_users()
    {
        using var t = new TempDir();
        string host = MakeHost(t);
        string dll = Build("New", Compiler, "helper.dll", "KERNEL32.dll");
        var fetcher = new FakeFetcher().Zip("PACKAGE.zip",
            ("d3d11.dll", dll),
            (Compiler, "Microsoft compiler 2"),
            ("helper.dll", Lib("helper", "deep.dll")),
            ("deep.dll", "deep"),
            ("d3d12.dll", Build("Another proxy")),
            ("sample.ini", "[Sample]"),
            ("licenses/THIRD.txt", "a license"),
            ("Mods/planted/mod.ini", "[TextureOverridePlanted]"),
            ("3DMigoto Loader.exe", "another loader"),
            ("d3dx_user.ini", "$saved = 99"));

        var result = await Run(host, fetcher);

        Assert.Equal(HostUpdateStatus.Updated, result.Status);
        Assert.Equal(new HostBuild("New", "2.0"), result.Build);
        Assert.Equal(CoreStrings.HostUpdateDone("New 2.0", "d3dx.previous.ini"), result.Message);
        Assert.Equal(dll, Read(host, "d3d11.dll"));
        Assert.Equal("Microsoft compiler 2", Read(host, Compiler));
        // a DLL an imported DLL imports comes too
        Assert.Equal("deep", Read(host, "deep.dll"));
        // nothing the DLL doesn't import is taken, another proxy DLL least of all
        Assert.False(File.Exists(Path.Combine(host, "d3d12.dll")));
        Assert.False(File.Exists(Path.Combine(host, "sample.ini")));
        Assert.False(Directory.Exists(Path.Combine(host, "licenses")));
        // the user's mods and saved in-game settings, and the loader, are never taken from a package
        Assert.Equal("[TextureOverrideJacket]", Read(host, @"Mods\jacket\mod.ini"));
        Assert.False(Directory.Exists(Path.Combine(host, "Mods", "planted")));
        Assert.Equal("loader", Read(host, "3DMigoto Loader.exe"));
        Assert.Equal("$saved = 1", Read(host, "d3dx_user.ini"));
        // nothing of the update's working folders is left behind
        Assert.DoesNotContain(Directory.GetDirectories(host), d => Path.GetFileName(d).StartsWith('.'));
    }

    // ---- the shader compiler -------------------------------------------------------------------

    [Fact]
    public async Task A_compiler_that_is_not_microsofts_is_left_in_the_package_and_the_hosts_stays()
    {
        using var t = new TempDir();
        string host = MakeHost(t);
        var fetcher = new FakeFetcher().Zip("FORK.zip",
            ("d3d11.dll", Build("Fork", Compiler)), (Compiler, "a wrapper that loads the real one from the game folder"));

        var result = await Run(host, fetcher);

        Assert.Equal(HostUpdateStatus.Updated, result.Status);
        Assert.Equal("Microsoft compiler 1", Read(host, Compiler));
        Assert.Equal(new[] { "d3d11.dll" }, HostUpdater.LastUpdate(host)!.Files);
    }

    [Fact]
    public async Task The_hosts_compiler_stays_when_the_update_that_installed_it_is_followed_by_one_without()
    {
        using var t = new TempDir();
        string host = MakeHost(t);
        await Run(host, new FakeFetcher().Zip("PACKAGE.zip",
            ("d3d11.dll", Build("New", Compiler)), (Compiler, "Microsoft compiler 2")));
        Assert.Contains(Compiler, HostUpdater.LastUpdate(host)!.Files);

        await Run(host, new FakeFetcher().Zip("FORK.zip", ("d3d11.dll", Build("Fork", Compiler)), (Compiler, "a wrapper")));

        Assert.Equal("Microsoft compiler 2", Read(host, Compiler));
    }

    [Fact]
    public async Task A_wrapper_already_in_the_host_goes_and_the_compiler_is_left_to_windows()
    {
        using var t = new TempDir();
        string host = MakeHost(t);
        // the same DLL as the release's, with a wrapper beside it: not current, though the DLL matches
        File.WriteAllText(Path.Combine(host, "d3d11.dll"), Build("Fork", Compiler));
        File.WriteAllText(Path.Combine(host, Compiler), "a wrapper");
        var fetcher = new FakeFetcher().Zip("FORK.zip", ("d3d11.dll", Build("Fork", Compiler)), (Compiler, "a wrapper"));

        var result = await Run(host, fetcher);

        Assert.Equal(HostUpdateStatus.Updated, result.Status);
        Assert.False(File.Exists(Path.Combine(host, Compiler)));
    }

    [Fact]
    public async Task A_build_whose_compiler_nothing_supplies_is_refused()
    {
        using var t = new TempDir();
        string host = MakeHost(t);
        File.WriteAllText(Path.Combine(host, Compiler), "a wrapper");
        var before = Snapshot(host);
        var dlls = new FakeDlls();
        dlls.Windows.Remove(Compiler);

        var result = await Run(host, new FakeFetcher().Zip("FORK.zip",
            ("d3d11.dll", Build("Fork", Compiler)), (Compiler, "a wrapper")), dlls: dlls);

        Assert.Equal(HostUpdateStatus.Failed, result.Status);
        Assert.Equal(CoreStrings.HostBuildNeedsCompiler("FORK.zip", Compiler), result.Message);
        Assert.Equal(before, Snapshot(host));
    }

    [Fact]
    public async Task A_build_that_imports_a_dll_nothing_supplies_is_refused_and_installs_once_windows_has_it()
    {
        using var t = new TempDir();
        string host = MakeHost(t);
        var before = Snapshot(host);
        var fetcher = new FakeFetcher().Zip("PACKAGE.zip", ("d3d11.dll", Build("New", "KERNEL32.dll", "helper.dll")));

        var refused = await Run(host, fetcher);

        Assert.Equal(CoreStrings.HostBuildNeedsDll("PACKAGE.zip", "helper.dll"), refused.Message);
        Assert.Equal(before, Snapshot(host));

        var dlls = new FakeDlls();
        dlls.Windows.Add("HELPER.DLL");
        Assert.Equal(HostUpdateStatus.Updated, (await Run(host, fetcher, dlls: dlls)).Status);
    }

    [Fact]
    public async Task A_missing_visual_cpp_runtime_dll_is_refused_with_where_to_get_it()
    {
        using var t = new TempDir();
        string host = MakeHost(t);
        var before = Snapshot(host);

        var result = await Run(host, new FakeFetcher().Zip("PACKAGE.zip", ("d3d11.dll", Build("New", "VCOMP140.DLL"))));

        Assert.Equal(CoreStrings.HostBuildNeedsVcRuntime("PACKAGE.zip", "VCOMP140.DLL"), result.Message);
        Assert.Equal(before, Snapshot(host));
    }

    [Fact]
    public async Task An_import_that_names_a_path_is_never_looked_for()
    {
        using var t = new TempDir();
        string host = MakeHost(t);
        File.WriteAllText(t.At("outside.dll"), "outside the host");
        var before = Snapshot(host);
        var dlls = new FakeDlls();
        dlls.Windows.Add(@"..\outside.dll");

        var result = await Run(host, new FakeFetcher().Zip("PACKAGE.zip",
            ("d3d11.dll", Build("New", @"..\outside.dll")), ("../outside.dll", "x")), dlls: dlls);

        Assert.Equal(CoreStrings.HostBuildNeedsDll("PACKAGE.zip", @"..\outside.dll"), result.Message);
        Assert.Equal(before, Snapshot(host));
        Assert.Equal("outside the host", File.ReadAllText(t.At("outside.dll")));
    }

    // ---- the ini, the record and what the last update left --------------------------------------

    [Fact]
    public async Task A_working_folder_an_earlier_update_left_goes_once_a_new_build_is_in()
    {
        using var t = new TempDir();
        string host = MakeHost(t);
        string stale = Path.Combine(host, ".host-update-0123", "old");
        Directory.CreateDirectory(stale);
        File.WriteAllText(Path.Combine(stale, "d3d11.dll"), "left by an update that was cut short");

        // a refused update leaves it alone: it may hold the only copy of a file
        await Run(host, new FakeFetcher().Zip("PACKAGE.zip", ("d3d11.dll", "not a build")));
        Assert.True(Directory.Exists(stale));

        await Run(host, new FakeFetcher().Zip("PACKAGE.zip", ("d3d11.dll", Marker + "New")));
        Assert.DoesNotContain(Directory.GetDirectories(host), d => Path.GetFileName(d).StartsWith('.'));
    }

    [Fact]
    public async Task The_ini_is_rebuilt_and_the_one_it_replaces_is_kept()
    {
        using var t = new TempDir();
        string host = MakeHost(t);
        string edited = Read(host, "d3dx.ini");

        await Run(host, new FakeFetcher().Zip("PACKAGE.zip", ("d3d11.dll", Marker + "New")));

        Assert.Equal(edited, Read(host, "d3dx.previous.ini"));
        Assert.Equal(Encoding.UTF8.GetString(HostTemplate.OwnIni()), Read(host, "d3dx.ini"), ignoreLineEndingDifferences: true);
        Assert.True(MigotoHost.CheckAt(host).HookPresent);
    }

    [Fact]
    public async Task A_packages_own_ini_is_layered_not_installed_as_it_is()
    {
        using var t = new TempDir();
        string host = MakeHost(t);
        var fetcher = new FakeFetcher().Zip("FORK.zip",
            ("d3d11.dll", Marker + "Fork"),
            ("d3dx.ini", "[Loader]\ntarget = Game.exe\n\n[System]\nfork_default = 1\n"));

        await Run(host, fetcher);

        string ini = Read(host, "d3dx.ini");
        Assert.Contains("[System]\nfork_default = 1\n", ini);
        Assert.Contains("target = GF2_Exilium.exe", ini);
        Assert.DoesNotContain("Game.exe", ini);
        Assert.Contains("FORK.zip", ini);
    }

    [Fact]
    public async Task A_packages_ini_written_for_another_dll_is_not_used()
    {
        using var t = new TempDir();
        string host = MakeHost(t);
        var fetcher = new FakeFetcher().Zip("FORK.zip",
            ("d3d11.dll", Build("Fork")),
            ("d3dx.ini", "[Loader]\ntarget = Game.exe\nmodule = d3d12.dll\n\n[DX12Gates]\nfork_default = 1\n"));

        await Run(host, fetcher);

        Assert.Equal(Encoding.UTF8.GetString(HostTemplate.OwnIni()), Read(host, "d3dx.ini"), ignoreLineEndingDifferences: true);
    }

    [Fact]
    public async Task The_update_records_where_the_build_came_from_and_what_it_installed()
    {
        using var t = new TempDir();
        string host = MakeHost(t);

        await Run(host, new FakeFetcher().Zip("PACKAGE.zip", ("d3d11.dll", Build("New", "extra.dll")), ("extra.dll", "x")));

        var record = HostUpdater.LastUpdate(host)!;
        Assert.Equal(Source, record.Source);
        Assert.Equal("v2", record.Release);
        Assert.Equal("PACKAGE.zip", record.Package);
        Assert.Equal(64, record.Sha256!.Length);
        Assert.Equal(new[] { "d3d11.dll", "extra.dll" }, record.Files);
    }

    [Fact]
    public async Task The_next_update_removes_what_the_last_one_installed_and_its_own_package_lacks()
    {
        using var t = new TempDir();
        string host = MakeHost(t);
        await Run(host, new FakeFetcher().Zip("FORK.zip", ("d3d11.dll", Build("Fork", "fork_only.dll")), ("fork_only.dll", "x")));
        Assert.True(File.Exists(Path.Combine(host, "fork_only.dll")));

        var result = await Run(host, new FakeFetcher().Zip("PACKAGE.zip", ("d3d11.dll", Marker + "New")));

        Assert.Equal(HostUpdateStatus.Updated, result.Status);
        Assert.False(File.Exists(Path.Combine(host, "fork_only.dll")));
        // a file that came with the app, which no update installed, stays
        Assert.Equal("Microsoft compiler 1", Read(host, Compiler));
    }

    // ---- which package and which folder --------------------------------------------------------

    [Fact]
    public async Task The_first_zip_holding_a_recognised_dll_is_the_package()
    {
        using var t = new TempDir();
        string host = MakeHost(t);
        var fetcher = new FakeFetcher()
            .Zip("NOTES.zip", ("readme.txt", "notes"))
            .Zip("PACKAGE.zip", ("d3d11.dll", Marker + "New"))
            .Zip("SYMBOLS.zip", ("d3d11.dll", Marker + "Symbols"));

        var result = await Run(host, fetcher);

        Assert.Equal(new HostBuild("New", "2.0"), result.Build);
        Assert.Equal("PACKAGE.zip", HostUpdater.LastUpdate(host)!.Package);
    }

    [Fact]
    public async Task The_folder_holding_the_recognised_dll_is_what_gets_installed()
    {
        using var t = new TempDir();
        string host = MakeHost(t);
        var fetcher = new FakeFetcher().Zip("PACKAGE.zip",
            ("x32/d3d11.dll", "a 32-bit build"),
            ("x32/only32.dll", "x"),
            ("x64/d3d11.dll", Build("New", "beside.dll", "only32.dll")),
            ("x64/beside.dll", "x"),
            ("x64/ShaderFixes/help.ini", "[help]"),
            ("readme.txt", "notes"));
        var dlls = new FakeDlls();
        dlls.Windows.Add("only32.dll");

        var result = await Run(host, fetcher, dlls: dlls);

        Assert.Equal(HostUpdateStatus.Updated, result.Status);
        Assert.Equal("x", Read(host, "beside.dll"));
        // an import is taken from beside the DLL, never from another folder of the zip
        Assert.False(File.Exists(Path.Combine(host, "only32.dll")));
        Assert.False(Directory.Exists(Path.Combine(host, "ShaderFixes")));
        Assert.False(File.Exists(Path.Combine(host, "readme.txt")));
        Assert.False(Directory.Exists(Path.Combine(host, "x64")));
    }

    [Fact]
    public async Task An_entry_that_would_land_outside_the_host_is_not_unpacked()
    {
        using var t = new TempDir();
        string host = MakeHost(t);
        var fetcher = new FakeFetcher().Zip("PACKAGE.zip",
            ("d3d11.dll", Marker + "New"),
            ("../escaped.dll", "x"),
            ("sub/../../escaped2.dll", "x"));

        var result = await Run(host, fetcher);

        Assert.Equal(HostUpdateStatus.Updated, result.Status);
        Assert.Empty(Directory.GetFiles(t.Root, "escaped*", SearchOption.AllDirectories));
    }

    // ---- refusals: nothing changes -------------------------------------------------------------

    [Fact]
    public async Task A_release_whose_dll_is_not_3DMigoto_is_refused_and_the_host_is_untouched()
    {
        using var t = new TempDir();
        string host = MakeHost(t);
        var before = Snapshot(host);

        var result = await Run(host, new FakeFetcher().Zip("OTHER.zip", ("d3d11.dll", "some other wrapper")));

        Assert.Equal(HostUpdateStatus.Failed, result.Status);
        Assert.Equal(CoreStrings.HostUpdateNotMigoto("OTHER.zip", CoreStrings.HostDllNotMigoto), result.Message);
        Assert.Equal(before, Snapshot(host));
    }

    [Fact]
    public async Task A_release_with_no_dll_or_no_zip_is_refused()
    {
        using var t = new TempDir();
        string host = MakeHost(t);
        var before = Snapshot(host);

        var noDll = await Run(host, new FakeFetcher().Zip("NOTES.zip", ("readme.txt", "notes")));
        var noZip = await Run(host, new FakeFetcher());

        Assert.Equal(CoreStrings.HostUpdateProblem(CoreStrings.HostPackageNoDll("v2")), noDll.Message);
        Assert.Equal(CoreStrings.HostUpdateProblem(CoreStrings.HostReleaseNoPackage("v2")), noZip.Message);
        Assert.Equal(before, Snapshot(host));
    }

    [Fact]
    public async Task A_download_that_does_not_match_the_listed_checksum_is_refused()
    {
        using var t = new TempDir();
        string host = MakeHost(t);
        var before = Snapshot(host);
        var fetcher = new FakeFetcher().Zip("PACKAGE.zip", sha256: new string('0', 64), ("d3d11.dll", Marker + "New"));

        var result = await Run(host, fetcher);

        Assert.Equal(CoreStrings.HostUpdateProblem(CoreStrings.HostDownloadMismatch("PACKAGE.zip")), result.Message);
        Assert.Equal(before, Snapshot(host));
    }

    [Fact]
    public async Task The_same_build_is_reported_as_current_and_the_edited_ini_is_left_alone()
    {
        using var t = new TempDir();
        string host = MakeHost(t);
        var before = Snapshot(host);

        var result = await Run(host, new FakeFetcher().Zip("PACKAGE.zip", ("d3d11.dll", Marker + "Old")));

        Assert.Equal(HostUpdateStatus.AlreadyCurrent, result.Status);
        Assert.Equal(CoreStrings.HostUpdateCurrent("Old 2.0"), result.Message);
        Assert.Equal(before, Snapshot(host));
    }

    [Fact]
    public async Task Nothing_is_requested_while_the_game_or_the_loader_runs()
    {
        using var t = new TempDir();
        string host = MakeHost(t);
        var fetcher = new FakeFetcher().Zip("PACKAGE.zip", ("d3d11.dll", Marker + "New"));

        var result = await Run(host, fetcher, busy: true);

        Assert.Equal(CoreStrings.HostUpdateHostBusy, result.Message);
        Assert.Equal(0, fetcher.Requests);
    }

    [Theory]
    [InlineData("https://gitlab.com/someone/fork")]
    [InlineData("the latest one")]
    public async Task An_address_that_is_not_a_github_repository_is_refused_before_any_request(string source)
    {
        using var t = new TempDir();
        string host = MakeHost(t);
        var fetcher = new FakeFetcher();

        var result = await Run(host, fetcher, source: source);

        Assert.Equal(CoreStrings.HostUpdateProblem(CoreStrings.HostSourceNotGitHub(source)), result.Message);
        Assert.Equal(0, fetcher.Requests);
    }

    [Fact]
    public async Task What_github_answers_is_named_in_the_failure()
    {
        using var t = new TempDir();
        string host = MakeHost(t);

        var missing = await Run(host, new FakeFetcher { ApiError = HttpStatusCode.NotFound });
        var limited = await Run(host, new FakeFetcher { ApiError = HttpStatusCode.Forbidden });
        var failing = await Run(host, new FakeFetcher { ApiError = HttpStatusCode.BadGateway });

        Assert.Equal(CoreStrings.HostUpdateProblem(CoreStrings.HostReleaseNotFound("someone/fork")), missing.Message);
        Assert.Equal(CoreStrings.HostUpdateRateLimited, limited.Message);
        Assert.Equal(CoreStrings.HostUpdateProblem(CoreStrings.HostGitHubStatus(502)), failing.Message);
    }

    [Fact]
    public async Task A_cancelled_update_stops_with_the_host_untouched()
    {
        using var t = new TempDir();
        string host = MakeHost(t);
        var before = Snapshot(host);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        var result = await Run(host, new FakeFetcher().Zip("PACKAGE.zip", ("d3d11.dll", Marker + "New")), cancel: cancel.Token);

        Assert.Equal(HostUpdateStatus.Stopped, result.Status);
        Assert.Equal(CoreStrings.HostUpdateStopped, result.Message);
        Assert.Equal(before, Snapshot(host));
    }

    // ---- a failed install is undone ------------------------------------------------------------

    [Fact]
    public async Task A_file_that_cannot_be_replaced_puts_back_the_ones_already_moved()
    {
        using var t = new TempDir();
        string host = MakeHost(t);
        var before = Snapshot(host);
        var fetcher = new FakeFetcher().Zip("PACKAGE.zip",
            ("d3d11.dll", Build("New", Compiler, "extra.dll")), (Compiler, "Microsoft compiler 2"), ("extra.dll", "x"));

        HostUpdateResult result;
        // held open the way a running game holds a DLL: the DLL before it in the install has already moved
        using (new FileStream(Path.Combine(host, Compiler), FileMode.Open, FileAccess.Read, FileShare.Read))
            result = await Run(host, fetcher);

        Assert.Equal(HostUpdateStatus.Failed, result.Status);
        Assert.StartsWith("Couldn't update 3DMigoto: couldn't replace its files.", result.Message);
        Assert.EndsWith("Nothing was changed.", result.Message);
        Assert.Contains(Apply.GameBusy.Steer, result.Message);
        Assert.Equal(before, Snapshot(host));
        Assert.Null(HostUpdater.LastUpdate(host));
    }

    [Fact]
    public async Task A_failure_at_the_last_file_puts_back_the_saved_ini_and_the_record_of_the_update_before()
    {
        using var t = new TempDir();
        string host = MakeHost(t);
        await Run(host, new FakeFetcher().Zip("FORK.zip", ("d3d11.dll", Build("Fork", "fork_only.dll")), ("fork_only.dll", "x")));
        var before = Snapshot(host);

        HostUpdateResult result;
        // the ini is the last file in: by then the new DLL, the saved ini and the stale file have all moved
        using (new FileStream(Path.Combine(host, "d3dx.ini"), FileMode.Open, FileAccess.Read, FileShare.Read))
            result = await Run(host, new FakeFetcher().Zip("PACKAGE.zip", ("d3d11.dll", Marker + "New")));

        Assert.Equal(HostUpdateStatus.Failed, result.Status);
        Assert.Equal(before, Snapshot(host));
        Assert.Equal("FORK.zip", HostUpdater.LastUpdate(host)!.Package);
    }

    [Fact]
    public async Task A_host_with_no_ini_gets_one_and_the_result_claims_no_saved_copy()
    {
        using var t = new TempDir();
        string host = MakeHost(t);
        File.Delete(Path.Combine(host, "d3dx.ini"));

        var result = await Run(host, new FakeFetcher().Zip("PACKAGE.zip", ("d3d11.dll", Marker + "New")));

        Assert.Equal(CoreStrings.HostUpdateDoneNoPrevious("New 2.0"), result.Message);
        Assert.False(File.Exists(Path.Combine(host, "d3dx.previous.ini")));
        Assert.True(MigotoHost.CheckAt(host).HookPresent);
    }
}
