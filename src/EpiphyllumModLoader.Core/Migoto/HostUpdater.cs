using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EpiphyllumModLoader.Core.Apply;

namespace EpiphyllumModLoader.Core.Migoto;

/// <summary>How a host update ended.</summary>
public enum HostUpdateStatus
{
    /// <summary>The package's files are in the host folder.</summary>
    Updated,
    /// <summary>The host already runs the release's DLL; nothing was touched.</summary>
    AlreadyCurrent,
    /// <summary>Nothing was installed; <see cref="HostUpdateResult.Message"/> says why.</summary>
    Failed,
    /// <summary>The caller cancelled before anything was installed.</summary>
    Stopped,
}

/// <summary>A host update's outcome, with the sentence to show for it.</summary>
/// <param name="Build">The build the host folder holds after the update, when it is known.</param>
public sealed record HostUpdateResult(HostUpdateStatus Status, string Message, HostBuild? Build);

/// <summary>What the last update put in the host folder, kept beside it as <c>host_update.json</c>: where the
/// package came from, and the files it installed, so the next update can remove the ones its own package
/// doesn't replace.</summary>
public sealed record HostUpdateRecord(string Source, string Release, string Package, string? Sha256,
    IReadOnlyList<string> Files);

/// <summary>
/// Replaces the bundled 3DMigoto with the build in a GitHub release. The release's zip packages are tried in
/// the order GitHub lists them; the first one holding a <c>d3d11.dll</c> that <see cref="MigotoDll"/>
/// recognises is the package, and the folder inside it that holds that DLL is the build's. A release with
/// no such DLL is refused before anything in the host folder changes.
///
/// <para>The install takes that DLL and the DLLs it imports that sit beside it in the package, and theirs in
/// turn. Nothing else in the package is taken: a release can also hold a build for another graphics API, a
/// launcher's files or sample configuration, none of which belong beside this loader. The shader compiler is
/// the one import with a rule of its own. A fork may put a wrapper under the compiler's name that loads the
/// real one from the game's folder, where this app puts nothing, so a package's compiler is taken only when
/// it is Microsoft's own; otherwise the host keeps the Microsoft compiler it has, or leaves the name to
/// Windows' copy. An import that neither the package, the host folder nor Windows can supply refuses the
/// update, since the game would start with a DLL that cannot load.</para>
///
/// <para><c>d3dx.ini</c> is rebuilt by <see cref="HostTemplate"/> with the file it replaces kept as
/// <c>d3dx.previous.ini</c>. Files are staged inside the host folder and moved into place one by one; a
/// move that fails moves the earlier ones back, so the host is the old build or the new one.</para>
/// </summary>
public static class HostUpdater
{
    /// <summary>The release the Settings field starts on: the maintained 3DMigoto build this app bundles.</summary>
    public const string DefaultSource = "https://github.com/SpectrumQT/XXMI-Libs-Package";

    /// <summary>The record of the last update, in the host folder.</summary>
    public const string RecordName = "host_update.json";

    /// <summary>The ini as it was before the last update, in the host folder.</summary>
    public const string PreviousIniName = "d3dx.previous.ini";

    private const string LoaderName = "3DMigoto Loader.exe";
    private const string UserIniName = "d3dx_user.ini";
    private const string ModsFolder = "Mods";
    private const string WorkPrefix = ".host-update-";

    private const long MaxPackageBytes = 256L * 1024 * 1024;
    private const long MaxInstallBytes = 512L * 1024 * 1024;
    private const int MaxInstallFiles = 2000;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true,
    };

    /// <summary>The record the last update left in <paramref name="hostDir"/>, or null when the host is as
    /// shipped or the record can't be read.</summary>
    public static HostUpdateRecord? LastUpdate(string hostDir)
    {
        try
        {
            string path = Path.Combine(hostDir, RecordName);
            return File.Exists(path) ? JsonSerializer.Deserialize<HostUpdateRecord>(File.ReadAllText(path), JsonOpts) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    /// <summary>Update the host in <paramref name="hostDir"/> from the release <paramref name="source"/>
    /// names.</summary>
    /// <param name="settings">The ini keys the app owns, written into the rebuilt ini.</param>
    /// <param name="hostBusy">Whether the game or the loader is running. Either holds the DLL open, and the
    /// game would go on running the old one.</param>
    /// <param name="progress">Told what the update is doing, as a status line.</param>
    /// <param name="dlls">What is read out of each DLL; <see cref="DllReader"/> unless a test supplies one.</param>
    public static async Task<HostUpdateResult> RunAsync(string source, string hostDir, HostSettings settings,
        Func<bool> hostBusy, IReleaseFetcher fetcher, IProgress<string>? progress, CancellationToken cancel,
        IDllReader? dlls = null)
    {
        dlls ??= new DllReader();
        if (ReleaseAddress.Parse(source) is not { } address)
            return Failed(CoreStrings.HostUpdateProblem(CoreStrings.HostSourceNotGitHub(source.Trim())));
        if (hostBusy()) return Failed(CoreStrings.HostUpdateHostBusy);

        string temp = Path.Combine(Path.GetTempPath(), "epiphyllum-mod-loader-host-" + Guid.NewGuid().ToString("N"));
        string work = Path.Combine(hostDir, WorkPrefix + Guid.NewGuid().ToString("N"));
        try
        {
            progress?.Report(CoreStrings.HostUpdateChecking(address.Name));
            if (Release.Parse(await fetcher.GetTextAsync(address.ApiUrl, cancel).ConfigureAwait(false)) is not { } release)
                return Failed(CoreStrings.HostUpdateProblem(CoreStrings.HostReleaseNotFound(address.Name)));

            Directory.CreateDirectory(temp);
            var zips = release.Assets
                .Where(a => a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && a.Size <= MaxPackageBytes)
                .ToList();
            if (zips.Count == 0)
                return Failed(CoreStrings.HostUpdateProblem(CoreStrings.HostReleaseNoPackage(release.Tag)));

            // The first zip holding a recognised DLL is the package. A zip with a d3d11.dll that isn't
            // 3DMigoto is remembered, so the refusal can say what was wrong with the closest candidate.
            (ReleaseAsset Asset, string Problem)? rejected = null;
            foreach (var asset in zips)
            {
                cancel.ThrowIfCancellationRequested();
                progress?.Report(CoreStrings.HostUpdateDownloading(asset.Name));
                string zipPath = Path.Combine(temp, "package-" + Guid.NewGuid().ToString("N") + ".zip");
                try
                {
                    // GitHub lists every file's size; one that grows past it mid-download is not that file
                    long cap = asset.Size > 0 ? asset.Size + 4096 : MaxPackageBytes;
                    await fetcher.DownloadAsync(asset.Url, zipPath, cap, cancel).ConfigureAwait(false);
                    string sha = Sha256(zipPath);
                    if (asset.Sha256 is { } listed && !string.Equals(listed, sha, StringComparison.OrdinalIgnoreCase))
                        return Failed(CoreStrings.HostUpdateProblem(CoreStrings.HostDownloadMismatch(asset.Name)));

                    using var zip = ZipFile.OpenRead(zipPath);
                    var found = FindBuild(zip, temp, dlls);
                    if (found.Root is null)
                    {
                        if (found.Problem is { } why) rejected ??= (asset, why);
                        continue;
                    }
                    string build = found.Build!.Value.ToString();

                    var plan = Stage(zip, found.Root, work, hostDir, dlls);
                    if (plan.Missing is { } missing)
                        return Failed(missing.Compiler ? CoreStrings.HostBuildNeedsCompiler(asset.Name, missing.Name)
                            : IsVcRuntime(missing.Name) ? CoreStrings.HostBuildNeedsVcRuntime(asset.Name, missing.Name)
                            : CoreStrings.HostBuildNeedsDll(asset.Name, missing.Name));

                    // Current means the install would change nothing: every file it brings is already there,
                    // byte for byte, and nothing in the host folder is in its way.
                    var leaving = plan.Remove.Concat(StaleFiles(hostDir, plan)).ToList();
                    if (leaving.Count == 0 && plan.Staged.All(f => SameFile(Path.Combine(work, "new", f), Path.Combine(hostDir, f))))
                        return new HostUpdateResult(HostUpdateStatus.AlreadyCurrent,
                            CoreStrings.HostUpdateCurrent(build), found.Build);

                    progress?.Report(CoreStrings.HostUpdateInstalling);
                    byte[] ini = HostTemplate.Build(plan.PackageIni, asset.Name, settings);
                    cancel.ThrowIfCancellationRequested();
                    if (hostBusy()) return Failed(CoreStrings.HostUpdateHostBusy);

                    var record = new HostUpdateRecord($"https://github.com/{address.Name}", release.Tag, asset.Name, sha,
                        plan.Staged.OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList());
                    bool hadIni = File.Exists(Path.Combine(hostDir, MigotoIni.FileName));
                    if (Install(hostDir, work, plan.Staged, leaving, ini, record) is { } failure) return Failed(failure);
                    RemoveStaleWork(hostDir, work);
                    return new HostUpdateResult(HostUpdateStatus.Updated,
                        hadIni ? CoreStrings.HostUpdateDone(build, PreviousIniName) : CoreStrings.HostUpdateDoneNoPrevious(build),
                        found.Build);
                }
                // not a zip, a zip that unpacks past its limits, or a download past its listed size
                catch (InvalidDataException)
                {
                    return Failed(CoreStrings.HostUpdateProblem(CoreStrings.HostPackageUnreadable(asset.Name)));
                }
            }

            return Failed(rejected is { } r
                ? CoreStrings.HostUpdateNotMigoto(r.Asset.Name, r.Problem)
                : CoreStrings.HostUpdateProblem(CoreStrings.HostPackageNoDll(release.Tag)));
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            return new HostUpdateResult(HostUpdateStatus.Stopped, CoreStrings.HostUpdateStopped, null);
        }
        catch (ReleaseFetchException e)
        {
            // Requests are made signed in as nobody, which GitHub allows a small number of per hour and network.
            if (e.Status is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
                return Failed(CoreStrings.HostUpdateRateLimited);
            string reason = e.Status == HttpStatusCode.NotFound ? CoreStrings.HostReleaseNotFound(address.Name)
                : e.Status is { } status ? CoreStrings.HostGitHubStatus((int)status)
                : e.TimedOut ? CoreStrings.HostGitHubTimeout
                : CoreStrings.HostGitHubUnreachable(e.Message);
            return Failed(CoreStrings.HostUpdateProblem(reason));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Everything that throws here ran before the install's first move: saving the download and
            // unpacking it into the working folders.
            return Failed(CoreStrings.HostUpdateUnpackFailed(e.Message));
        }
        finally
        {
            TryDeleteDir(temp);
            TryDeleteDir(work);
        }
    }

    private static HostUpdateResult Failed(string message) => new(HostUpdateStatus.Failed, message, null);

    // ---- finding the build in a package --------------------------------------------------------

    /// <summary>The package folder holding a recognised DLL, shallowest first; or the problem with the
    /// shallowest DLL that wasn't recognised; or neither, when the zip holds no <c>d3d11.dll</c> at all.</summary>
    private static (string? Root, HostBuild? Build, string? Problem) FindBuild(ZipArchive zip,
        string temp, IDllReader dlls)
    {
        var candidates = zip.Entries
            .Where(e => string.Equals(e.Name, MigotoDll.FileName, StringComparison.OrdinalIgnoreCase))
            .Select(e => (Entry: e, Path: Normalize(e.FullName)))
            .Where(c => c.Path is not null)
            .OrderBy(c => c.Path!.Count(ch => ch == '/'))
            .ThenBy(c => c.Path, StringComparer.OrdinalIgnoreCase);
        string? problem = null;
        foreach (var (entry, path) in candidates)
        {
            if (entry.Length > MaxPackageBytes) continue;
            string dir = Path.Combine(temp, "dll-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string dll = Path.Combine(dir, MigotoDll.FileName);
            Extract(entry, dll, entry.Length);
            var verdict = dlls.Identify(dll);
            if (verdict.Build is { } build)
                return (path![..^MigotoDll.FileName.Length], build, null);
            problem ??= verdict.Problem;
        }
        return (null, null, problem);
    }

    /// <summary>A zip entry's path with forward slashes, or null when it could land outside the folder it is
    /// unpacked into: a rooted path, a drive, or a parent step.</summary>
    private static string? Normalize(string fullName)
    {
        string path = fullName.Replace('\\', '/');
        if (path.Length == 0 || path.StartsWith('/') || path.Contains(':')) return null;
        foreach (string part in path.Split('/'))
            if (part is ".." or ".") return null;
        return path;
    }

    // ---- staging -------------------------------------------------------------------------------

    /// <summary>What an install will do, worked out before anything in the host folder moves.</summary>
    /// <param name="Staged">The files unpacked into <c>&lt;work&gt;\new</c>, by name.</param>
    /// <param name="Remove">Host files in the new build's way: a compiler under a name the build imports
    /// that isn't Microsoft's, where Windows has one that is.</param>
    /// <param name="Retain">Host files the new build imports and its package doesn't supply. They stay even
    /// if an earlier update installed them.</param>
    /// <param name="PackageIni">The package's own <c>d3dx.ini</c>, when it has one.</param>
    /// <param name="Missing">An import nothing can supply, which refuses the update.</param>
    private sealed record Plan(List<string> Staged, List<string> Remove, HashSet<string> Retain, byte[]? PackageIni,
        (string Name, bool Compiler)? Missing);

    /// <summary>Unpack the build in the package folder <paramref name="root"/> into <c>&lt;work&gt;\new</c>:
    /// the DLL, then each DLL an unpacked one imports that sits in the same folder. An import the package
    /// doesn't supply is left to the host folder or to Windows, and to nothing refuses the update.</summary>
    private static Plan Stage(ZipArchive zip, string root, string work, string hostDir, IDllReader dlls)
    {
        // The package folder's own files by name. A DLL's imports are found beside it, never in a subfolder.
        var beside = new Dictionary<string, (string Name, ZipArchiveEntry Entry)>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in zip.Entries)
        {
            if (Normalize(entry.FullName) is not { } path || !path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
            string rel = path[root.Length..];
            if (IsPlainName(rel)) beside.TryAdd(rel, (rel, entry));
        }

        byte[]? packageIni = null;
        if (beside.TryGetValue(MigotoIni.FileName, out var packaged))
        {
            if (packaged.Entry.Length > 16 * 1024 * 1024) throw new InvalidDataException("d3dx.ini is too large.");
            using var memory = new MemoryStream();
            using (var source = packaged.Entry.Open()) source.CopyTo(memory);
            packageIni = memory.ToArray();
        }

        string dest = Path.Combine(work, "new");
        Directory.CreateDirectory(dest);
        var staged = new List<string>();
        var remove = new List<string>();
        var retain = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var asked = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { MigotoDll.FileName };
        var queue = new Queue<string>();
        queue.Enqueue(MigotoDll.FileName);
        long budget = MaxInstallBytes;
        while (queue.Count > 0)
        {
            string name = queue.Dequeue();
            if (beside.TryGetValue(name, out var found) && !IsKept(name, name))
            {
                if (staged.Count >= MaxInstallFiles) throw new InvalidDataException("The package holds too many files.");
                string file = Path.Combine(dest, found.Name);
                budget -= Extract(found.Entry, file, budget);
                if (!IsCompiler(name) || dlls.IsMicrosofts(file))
                {
                    staged.Add(found.Name);
                    foreach (string import in dlls.Imports(file))
                        if (asked.Add(import)) queue.Enqueue(import);
                    continue;
                }
                File.Delete(file);   // a compiler that isn't Microsoft's: the name is settled below
            }

            // Not from the package. An import that names a path is not a name Windows would find anywhere.
            string inHost = Path.Combine(hostDir, name);
            bool hostHas = IsPlainName(name) && File.Exists(inHost);
            bool windowsHas = IsPlainName(name) && dlls.WindowsHas(name);
            if (IsCompiler(name))
            {
                if (hostHas && dlls.IsMicrosofts(inHost)) retain.Add(name);
                else if (!windowsHas) return new Plan(staged, remove, retain, packageIni, (name, true));
                else if (hostHas) remove.Add(name);
            }
            else if (hostHas) retain.Add(name);
            else if (!windowsHas) return new Plan(staged, remove, retain, packageIni, (name, false));
        }
        return new Plan(staged, remove, retain, packageIni, null);
    }

    /// <summary>A file name and nothing more: no folder, no drive.</summary>
    private static bool IsPlainName(string name) =>
        name.Length > 0 && name is not ("." or "..") && name.IndexOfAny(['/', '\\', ':']) < 0;

    /// <summary>Whether a DLL name is Microsoft's HLSL compiler's, in any of its numbered versions.</summary>
    private static bool IsCompiler(string name) =>
        name.StartsWith("d3dcompiler_", StringComparison.OrdinalIgnoreCase)
        && name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a DLL name belongs to the Visual C++ runtime, which Windows gets from Microsoft's
    /// redistributable installer and from nowhere else.</summary>
    private static bool IsVcRuntime(string name) =>
        new[] { "vcomp140", "vcruntime140", "msvcp140", "concrt140" }
            .Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    /// <summary>The files the last update installed that this one neither brings nor still needs.</summary>
    private static List<string> StaleFiles(string hostDir, Plan plan)
    {
        var keep = new HashSet<string>(plan.Staged, StringComparer.OrdinalIgnoreCase);
        keep.UnionWith(plan.Retain);
        keep.UnionWith(plan.Remove);   // already leaving
        return (LastUpdate(hostDir)?.Files ?? Array.Empty<string>())
            .Where(rel => !keep.Contains(rel) && IsInside(hostDir, rel) && File.Exists(Path.Combine(hostDir, rel)))
            .ToList();
    }

    private static bool SameFile(string a, string b) => File.Exists(a) && File.Exists(b) && Sha256(a) == Sha256(b);

    /// <summary>Whether a package path names something an install leaves as it is in the host folder: the
    /// user's mods and saved in-game settings, the loader, and the files this app writes there itself.</summary>
    private static bool IsKept(string rel, string top) =>
        string.Equals(top, ModsFolder, StringComparison.OrdinalIgnoreCase)
        || top.StartsWith(WorkPrefix, StringComparison.OrdinalIgnoreCase)
        || string.Equals(top, LibraryWorkingFolder, StringComparison.OrdinalIgnoreCase)
        || Kept.Contains(rel);

    private const string LibraryWorkingFolder = ".epiphyllum-mod-loader-swap";

    private static readonly HashSet<string> Kept = new(StringComparer.OrdinalIgnoreCase)
    {
        LoaderName, UserIniName, RecordName, PreviousIniName,
    };

    /// <summary>Write an entry out, counting the bytes actually produced rather than trusting the size the
    /// zip declares. Returns the count.</summary>
    private static long Extract(ZipArchiveEntry entry, string file, long budget)
    {
        using var source = entry.Open();
        using var output = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None);
        byte[] buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            total += read;
            if (total > budget) throw new InvalidDataException("The package unpacks to more than it should.");
            output.Write(buffer, 0, read);
        }
        return total;
    }

    // ---- the install ---------------------------------------------------------------------------

    /// <summary>Move the staged files and the rebuilt ini into the host folder, setting each file they
    /// replace aside first, and take out the files in <paramref name="leaving"/>. The ini
    /// being replaced and the update's record go in by the same moves, as <c>d3dx.previous.ini</c> and
    /// <c>host_update.json</c>, so a failure undoes them with the rest. Null on success. On a failure every
    /// move so far is undone and the message says nothing changed; if the undo itself fails the message
    /// says the host needs restoring.</summary>
    private static string? Install(string hostDir, string work, List<string> staged, List<string> leaving, byte[] ini,
        HostUpdateRecord record)
    {
        string fresh = Path.Combine(work, "new");
        string old = Path.Combine(work, "old");
        // (where it goes, where the file it replaced was set aside or null, whether the new file is in)
        var done = new List<(string Dest, string? SetAside, bool Placed)>();
        try
        {
            File.WriteAllBytes(Path.Combine(fresh, MigotoIni.FileName), ini);
            File.WriteAllText(Path.Combine(fresh, RecordName), JsonSerializer.Serialize(record, JsonOpts));
            var incoming = new List<string> { MigotoDll.FileName };   // the file most likely held open goes first
            incoming.AddRange(staged.Where(f => !string.Equals(f, MigotoDll.FileName, StringComparison.OrdinalIgnoreCase)));
            // The ini the update replaces stays beside the new one: it may hold the user's own edits.
            string hostIni = Path.Combine(hostDir, MigotoIni.FileName);
            if (File.Exists(hostIni))
            {
                File.Copy(hostIni, Path.Combine(fresh, PreviousIniName), overwrite: true);
                incoming.Add(PreviousIniName);
            }
            incoming.Add(MigotoIni.FileName);

            foreach (string rel in incoming)
            {
                string dest = Path.Combine(hostDir, rel);
                string? aside = null;
                if (File.Exists(dest))
                {
                    aside = Path.Combine(old, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(aside)!);
                    File.Move(dest, aside);
                }
                done.Add((dest, aside, false));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Move(Path.Combine(fresh, rel), dest);
                done[^1] = (dest, aside, true);
            }

            var keep = new HashSet<string>(incoming, StringComparer.OrdinalIgnoreCase);
            foreach (string rel in leaving)
            {
                string gone = Path.Combine(hostDir, rel);
                if (keep.Contains(rel) || !File.Exists(gone)) continue;
                string aside = Path.Combine(old, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(aside)!);
                File.Move(gone, aside);
                done.Add((gone, aside, false));
            }

            // The record goes in last: it describes an install that is complete.
            string recordPath = Path.Combine(hostDir, RecordName);
            string? recordAside = null;
            if (File.Exists(recordPath))
            {
                recordAside = Path.Combine(old, RecordName);
                File.Move(recordPath, recordAside);
            }
            done.Add((recordPath, recordAside, false));
            File.Move(Path.Combine(fresh, RecordName), recordPath);
            done[^1] = (recordPath, recordAside, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try
            {
                for (int i = done.Count - 1; i >= 0; i--)
                {
                    var (dest, aside, placed) = done[i];
                    if (placed) File.Delete(dest);
                    if (aside is not null) File.Move(aside, dest);
                }
            }
            catch (Exception undo) when (undo is IOException or UnauthorizedAccessException)
            {
                return CoreStrings.HostUpdateBroken(undo.Message);
            }
            return CoreStrings.HostUpdateInstallFailed(e.Message + GameBusy.SteerFor(e));
        }
        return null;
    }

    /// <summary>Whether a recorded path stays inside the host folder. The record is a file on disk, so it is
    /// read as carefully as a package.</summary>
    private static bool IsInside(string hostDir, string rel)
    {
        if (Path.IsPathRooted(rel) || Normalize(rel) is null) return false;
        string root = Path.GetFullPath(hostDir) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(Path.Combine(hostDir, rel)).StartsWith(root, StringComparison.OrdinalIgnoreCase)
            && !IsKept(rel.Replace('\\', '/'), rel.Replace('\\', '/').Split('/')[0])
            && !string.Equals(rel, MigotoIni.FileName, StringComparison.OrdinalIgnoreCase);
    }

    private static string Sha256(string file)
    {
        using var stream = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    /// <summary>Remove the working folders earlier updates left behind when they were cut short. Done only
    /// once a new build is fully in place, when nothing in them is the only copy of anything in use.</summary>
    private static void RemoveStaleWork(string hostDir, string current)
    {
        try
        {
            foreach (string dir in Directory.GetDirectories(hostDir, WorkPrefix + "*"))
                if (!string.Equals(dir, current, StringComparison.OrdinalIgnoreCase)) TryDeleteDir(dir);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static void TryDeleteDir(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
