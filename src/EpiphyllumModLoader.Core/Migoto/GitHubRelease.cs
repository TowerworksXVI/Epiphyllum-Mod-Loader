using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EpiphyllumModLoader.Core.Migoto;

/// <summary>
/// A GitHub repository's release as the address in Settings names it: the repository alone means its latest
/// release, and a release page's own address (<c>…/releases/tag/v1.2.3</c>) means that release.
/// </summary>
public sealed record ReleaseAddress(string Owner, string Repo, string? Tag)
{
    private static readonly Regex Shape = new(
        @"^(?:https?://)?(?:www\.)?github\.com/(?<owner>[A-Za-z0-9](?:[A-Za-z0-9-]{0,38}))/(?<repo>[A-Za-z0-9._-]{1,100}?)(?:\.git)?" +
        @"(?:/releases(?:/latest|/tag/(?<tag>[^/?#]+))?)?/?$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>The repository as <c>owner/repo</c>.</summary>
    public string Name => $"{Owner}/{Repo}";

    /// <summary>The GitHub API address that describes the release.</summary>
    public string ApiUrl => Tag is null
        ? $"https://api.github.com/repos/{Owner}/{Repo}/releases/latest"
        : $"https://api.github.com/repos/{Owner}/{Repo}/releases/tags/{Uri.EscapeDataString(Tag)}";

    /// <summary>Read an address typed or pasted into Settings, or null when it isn't a GitHub repository's.</summary>
    public static ReleaseAddress? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var m = Shape.Match(text.Trim());
        if (!m.Success) return null;
        string repo = m.Groups["repo"].Value;
        if (repo is "." or "..") return null;
        string? tag = m.Groups["tag"].Success ? Uri.UnescapeDataString(m.Groups["tag"].Value) : null;
        return new ReleaseAddress(m.Groups["owner"].Value, repo, tag);
    }
}

/// <summary>One file attached to a release.</summary>
/// <param name="Sha256">The file's SHA-256 as GitHub lists it, lower-case hex, or null when it lists none.</param>
public sealed record ReleaseAsset(string Name, string Url, long Size, string? Sha256);

/// <summary>A release as the GitHub API describes it: its tag and attached files, in the API's order.</summary>
public sealed record Release(string Tag, IReadOnlyList<ReleaseAsset> Assets)
{
    private const string DigestPrefix = "sha256:";

    /// <summary>Read the API's JSON, or null when it isn't a release. An attached file is listed only when
    /// its download address is an https one.</summary>
    public static Release? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Text(root, "tag_name") is not { Length: > 0 } tag) return null;
            var assets = new List<ReleaseAsset>();
            if (root.TryGetProperty("assets", out var list) && list.ValueKind == JsonValueKind.Array)
                foreach (var a in list.EnumerateArray())
                {
                    if (a.ValueKind != JsonValueKind.Object) continue;
                    if (Text(a, "name") is not { Length: > 0 } name) continue;
                    if (Text(a, "browser_download_url") is not { } url
                        || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) continue;
                    long size = a.TryGetProperty("size", out var s) && s.TryGetInt64(out long n) ? n : 0;
                    string? digest = Text(a, "digest");
                    string? sha = digest is not null && digest.StartsWith(DigestPrefix, StringComparison.OrdinalIgnoreCase)
                        ? digest[DigestPrefix.Length..].ToLowerInvariant()
                        : null;
                    assets.Add(new ReleaseAsset(name, url, size, sha));
                }
            return new Release(tag, assets);
        }
        catch (JsonException) { return null; }
    }

    private static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
