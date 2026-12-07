using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace EpiphyllumModLoader.Core.Library;

/// <summary>
/// Whether a mod without the <c>requires_gpu_skinning</c> marker needs the game's GPU skinning on, read from
/// the text of its ini files alone. With GPU skinning on, the game skins each part in a pass of its own that
/// takes the rest-pose vertices, the weights bound at <c>vb2</c> and the bone matrices, and writes a buffer
/// sized for the part's original vertex count. A mod that hands the game geometry it has not posed itself
/// relies on that pass, and says so in one of three ways:
///
/// <list type="bullet">
/// <item>a section resizes the pass's output: <c>override_vertex_count</c> or <c>override_byte_stride</c>;</item>
/// <item>a section binds weights of the mod's own: <c>vb2</c> assigned a resource the mod defines;</item>
/// <item>the mod runs a stream-output pass itself: a resource whose <c>bind_flags</c> include
/// <c>stream_output</c>, or anything bound to <c>so0</c>.</item>
/// </list>
///
/// <para>No hash is computed and no game file is read. A mod that swaps same-count rest-pose geometry and
/// reuses the game's weights trips none of these and is not recognised; its author's marker is the way to
/// say so.</para>
/// </summary>
public static class GpuSkinningNeed
{
    /// <summary>An ini past this size is not read. Mod inis run to a few hundred kilobytes; a file this
    /// large is not one worth holding in memory to answer a yes-or-no question.</summary>
    private const long MaxIniBytes = 16L * 1024 * 1024;

    /// <summary>The folder-name stem the bundled host skips at every depth, so an ini under it is never
    /// loaded. The mod's own folder may carry it: that is how a mod is switched off.</summary>
    private const string HostSkips = "DISABLED";

    /// <summary>One ini's answer, kept by path while its size and write time stay the same. The library is
    /// re-read after every operation, and a mod's ini text doesn't change between two of them.</summary>
    private static readonly ConcurrentDictionary<string, (long Length, DateTime Written, IniFacts Facts)> Cache =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What one ini contributes: whether it trips a rule by itself, the resources it defines, and
    /// the resources it binds at <c>vb2</c>. The last two meet across the mod's files.</summary>
    internal sealed record IniFacts(bool Needs, IReadOnlyList<string> Defines, IReadOnlyList<string> BindsAsWeights);

    /// <summary>Whether the ini files under <paramref name="modDir"/> show the mod needs GPU skinning. Files
    /// the host would not load are left out. A folder or file that can't be read contributes nothing.</summary>
    public static bool InFolder(string modDir)
    {
        var facts = new List<IniFacts>();
        foreach (string ini in LoadedInis(modDir))
        {
            try
            {
                var file = new FileInfo(ini);
                if (!file.Exists || file.Length > MaxIniBytes) continue;
                if (!Cache.TryGetValue(ini, out var hit) || hit.Length != file.Length || hit.Written != file.LastWriteTimeUtc)
                {
                    hit = (file.Length, file.LastWriteTimeUtc, Read(File.ReadAllText(ini)));
                    Cache[ini] = hit;
                }
                facts.Add(hit.Facts);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return Decide(facts);
    }

    /// <summary>The rule over a mod's ini texts.</summary>
    public static bool InText(IEnumerable<string> iniTexts) => Decide(iniTexts.Select(Read).ToList());

    private static bool Decide(IReadOnlyList<IniFacts> facts)
    {
        if (facts.Any(f => f.Needs)) return true;
        var defined = new HashSet<string>(facts.SelectMany(f => f.Defines), StringComparer.OrdinalIgnoreCase);
        return facts.SelectMany(f => f.BindsAsWeights).Any(defined.Contains);
    }

    /// <summary>The ini files the host loads from a mod folder: every <c>.ini</c> at any depth, outside
    /// subfolders whose name starts with the stem the host skips.</summary>
    private static IEnumerable<string> LoadedInis(string modDir)
    {
        var pending = new Stack<string>();
        pending.Push(modDir);
        while (pending.Count > 0)
        {
            string dir = pending.Pop();
            string[] files, dirs;
            try
            {
                files = Directory.GetFiles(dir, "*.ini");
                dirs = Directory.GetDirectories(dir);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            foreach (string file in files)
                if (!Path.GetFileName(file).StartsWith(HostSkips, StringComparison.OrdinalIgnoreCase))
                    yield return file;
            foreach (string sub in dirs)
                if (!Path.GetFileName(sub).StartsWith(HostSkips, StringComparison.OrdinalIgnoreCase))
                    pending.Push(sub);
        }
    }

    /// <summary>Read one ini's text for the three rules.</summary>
    internal static IniFacts Read(string text)
    {
        bool needs = false, inResource = false;
        var defines = new List<string>();
        var weights = new List<string>();
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == ';') continue;
            if (line[0] == '[')
            {
                int close = line.IndexOf(']');
                string section = close > 0 ? line[1..close].Trim() : "";
                inResource = section.StartsWith("Resource", StringComparison.OrdinalIgnoreCase);
                if (inResource) defines.Add(section);
                continue;
            }

            int equals = line.IndexOf('=');
            if (equals < 1) continue;
            string key = LastWord(line[..equals]);
            string value = line[(equals + 1)..];
            int comment = value.IndexOf(';');
            if (comment >= 0) value = value[..comment];
            value = value.Trim();

            if (Is(key, "override_vertex_count") || Is(key, "override_byte_stride") || Is(key, "so0")) needs = true;
            else if (Is(key, "vb2")) weights.Add(LastWord(value));
            else if (inResource && Is(key, "bind_flags") && Flags(value).Any(f => Is(f, "stream_output"))) needs = true;
        }
        return new IniFacts(needs, defines, weights);
    }

    private static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>The last word of a key or a value: the key after a <c>pre</c> or <c>post</c>, the resource
    /// after a <c>ref</c> or <c>copy</c>.</summary>
    private static string LastWord(string text)
    {
        string trimmed = text.Trim();
        int space = trimmed.LastIndexOfAny([' ', '\t']);
        return space < 0 ? trimmed : trimmed[(space + 1)..];
    }

    private static IEnumerable<string> Flags(string value) =>
        value.Split([' ', '\t', ',', '|'], StringSplitOptions.RemoveEmptyEntries);
}
