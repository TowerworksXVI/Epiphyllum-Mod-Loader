using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;

namespace EpiphyllumModLoader.Core.Library;

public enum KeyAction { Unknown, ToggleMod, Toggle, Hold, Cycle, Previous, SelectState }
public sealed record ModKeybind(string Keys, KeyAction Action, IReadOnlyList<string> SharedWith,
    string? StateLabel = null, int? StateNumber = null)
{
    internal KeyLocation? Location { get; init; }
    public bool CanChange => Location is not null;
    /// <summary>The app's own 3DMigoto configuration binds keys that fire on this press.</summary>
    public bool UsedByApp { get; init; }
}

internal sealed record KeyLocation(string Root, string File, byte[] Digest, int Line, string Value);

public sealed partial record ModKeybinds(IReadOnlyList<ModKeybind> Rows, bool Incomplete)
{
    /// <param name="hostIni">The installed <c>d3dx.ini</c>, whose keys are the app's own in game.</param>
    public static ModKeybinds Read(LibraryEntry selected, IEnumerable<LibraryEntry> library,
        CancellationToken cancellation = default, string? hostIni = null)
    {
        bool incomplete = false;
        List<Binding> Scan(LibraryEntry mod)
        {
            var result = new List<Binding>();
            foreach (string ini in ModIniFiles.Under(mod.ModDir, () => incomplete = true))
            {
                cancellation.ThrowIfCancellationRequested();
                try
                {
                    if (new FileInfo(ini).Length > ModIniFiles.MaxBytes) { incomplete = true; continue; }
                    if (mod == selected)
                    {
                        byte[] bytes = File.ReadAllBytes(ini);
                        var file = new KeyLocation(Path.TrimEndingDirectorySeparator(Path.GetFullPath(mod.ModDir)), ini, SHA256.HashData(bytes), 0, "");
                        using var reader = new StreamReader(new MemoryStream(bytes));
                        Parse(reader, result, cancellation, file);
                    }
                    else
                    {
                        using var reader = File.OpenText(ini);
                        Parse(reader, result, cancellation);
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { incomplete = true; }
            }
            return result;
        }

        var own = Scan(selected).GroupBy(b => b.Chord).Select(group =>
        {
            var first = group.First();
            // A single displayed shortcut may drive several sections or files. Never silently
            // change only one of them, or discard custom negative key conditions.
            if (group.Count() > 1 || selected.Status == LibraryStatus.Duplicate || first.HasCustomExclusions)
                first.Location = null;
            return first;
        }).ToList();
        if (own.Count == 0) return new(Array.Empty<ModKeybind>(), incomplete);
        var labels = ReadActions(selected.ModDir);
        var others = new List<(string Name, Binding Key)>();
        var host = new List<Binding>();
        if (selected.Enabled)
        {
            // A missing file is a host with no configuration, which binds nothing.
            if (hostIni != null && File.Exists(hostIni))
            {
                try
                {
                    using var reader = File.OpenText(hostIni);
                    Parse(reader, host, cancellation, hostSettings: true);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { incomplete = true; }
            }
            foreach (var other in library)
            {
                if (!other.Enabled || other.Key.Equals(selected.Key, StringComparison.OrdinalIgnoreCase)) continue;
                var keys = Scan(other);
                others.AddRange(keys.Select(k => (other.Name, k)));
            }
        }
        return new(own.Select(binding =>
        {
            // Generated sections retain the identity of the action when its key changes.
            var info = labels.GetValueOrDefault(binding.ActionId ?? binding.Label);
            return new ModKeybind(binding.Label, info?.Action ?? binding.Action,
                Sharing(binding, others),
                info?.Label, info?.Number) { Location = binding.Location, UsedByApp = host.Any(binding.Overlaps) };
        }).ToList(), incomplete) { OtherKeys = others, OwnKeys = own, HostKeys = host };
    }

    private sealed record ActionInfo(KeyAction Action, string? Label = null, int? Number = null);

    // Multiple key lines are alternatives. A cycle can also step backwards and its type can
    // appear after the bindings. Ignore similarly named settings outside [Key...] sections.
    // The host's own file also binds keys by setting name in the sections below.
    private static void Parse(TextReader reader, List<Binding> result, CancellationToken cancellation,
        KeyLocation? file = null, bool hostSettings = false)
    {
        var keys = new List<(string Value, bool Back, int Line)>();
        int lineNumber = 0;
        string? actionId = null;
        KeyAction action = KeyAction.Unknown;
        void Finish()
        {
            foreach (var (value, back, number) in keys)
            {
                if (back && action != KeyAction.Cycle) continue;
                if (Binding.From(value, back ? KeyAction.Previous : action) is { } binding)
                {
                    binding.ActionId = actionId;
                    if (file != null) binding.Location = file with { Line = number, Value = value };
                    result.Add(binding);
                }
            }
            keys.Clear();
            action = KeyAction.Unknown;
        }

        bool inKey = false;
        string section = "";
        while (reader.ReadLine() is { } raw)
        {
            lineNumber++;
            cancellation.ThrowIfCancellationRequested();
            string line = raw.Trim();
            if (line.StartsWith('['))
            {
                if (inKey) Finish();
                inKey = line.StartsWith("[Key", StringComparison.OrdinalIgnoreCase) && line.Contains(']');
                int close = line.IndexOf(']');
                section = close > 0 ? line[1..close].Trim().ToLowerInvariant() : "";
                const string prefix = "[Key_zz_key_";
                actionId = inKey && line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    ? line[prefix.Length..line.IndexOf(']')].ToUpperInvariant() : null;
                continue;
            }
            if ((!inKey && !hostSettings) || line.StartsWith(';')) continue;
            int eq = line.IndexOf('=');
            if (eq < 1) continue;
            string name = line[..eq].Trim().ToLowerInvariant();
            string value = line[(eq + 1)..].Trim();
            if (!inKey)
            {
                if (IsHostKeySetting(section, name) && Binding.From(value, KeyAction.Unknown) is { } key)
                    result.Add(key);
                continue;
            }
            // A semicolon can itself be the key. Preserve a following comment when editing.
            int comment = value.IndexOf(';');
            if (comment >= 0 && name is "key" or "back")
            {
                var before = value[..comment].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (before.All(Binding.IsModifier)) comment = value.IndexOf(';', comment + 1);
            }
            if (comment >= 0) value = value[..comment].TrimEnd();
            if (name is "key" or "back") keys.Add((value, name == "back", lineNumber));
            if (name == "type") action = value.ToLowerInvariant() switch
            {
                "cycle" => KeyAction.Cycle, "toggle" => KeyAction.Toggle, "hold" => KeyAction.Hold,
                _ => KeyAction.Unknown,
            };
        }
        Finish();
    }

    // The settings 3DMigoto registers as keys outside [Key...] sections. Every other setting of
    // these sections is a plain value.
    private static bool IsHostKeySetting(string section, string name) => section switch
    {
        "hunting" => name is "reload_fixes" or "reload_config" or "wipe_user_config" or "toggle_hunting"
                or "done_hunting" or "show_original" or "analyse_frame" or "kill_deferred"
                or "monitor_performance" or "freeze_performance_monitor"
            || (name.StartsWith("next_", StringComparison.Ordinal) || name.StartsWith("previous_", StringComparison.Ordinal)
                || name.StartsWith("mark_", StringComparison.Ordinal)) && name != "mark_snapshot"
            || name.StartsWith("tune", StringComparison.Ordinal)
                && (name.EndsWith("_up", StringComparison.Ordinal) || name.EndsWith("_down", StringComparison.Ordinal)),
        "device" => name is "toggle_full_screen" or "force_full_screen_on_key",
        "input" => name == "toggle_input",
        _ => false,
    };

    // The Lab's optional import data can describe a binding, but only the ini establishes a key.
    private static Dictionary<string, ActionInfo> ReadActions(string dir)
    {
        var labels = new Dictionary<string, ActionInfo>();
        void Remember(string id, ActionInfo info)
        {
            if (!labels.TryAdd(id, info) && labels[id] != info) labels[id] = new(KeyAction.Unknown);
        }
        void Add(JsonElement obj, string field, KeyAction action)
        {
            if (!obj.TryGetProperty(field, out var key) || key.ValueKind != JsonValueKind.String
                || Binding.From(key.GetString()!, action) is not { } binding) return;
            var info = new ActionInfo(action);
            if (action == KeyAction.SelectState)
            {
                string? label = obj.TryGetProperty("state_label", out var text) ? text.GetString()?.Trim() : null;
                int? number = obj.TryGetProperty("state", out var state) && state.TryGetInt32(out int index)
                    && index is >= 0 and < int.MaxValue ? index + 1 : null;
                info = new(action, label, number);
            }
            Remember(binding.Label, info);
            Remember(key.GetString()!.Trim().ToUpperInvariant().Replace(' ', '_'), info);
        }
        try
        {
            var file = new FileInfo(Path.Combine(dir, "repair.json"));
            if (!file.Exists || file.Length > ModIniFiles.MaxBytes) return labels;
            using var input = file.OpenRead();
            using var doc = JsonDocument.Parse(input);
            var root = doc.RootElement;
            Add(root, "toggle_key", KeyAction.ToggleMod);
            foreach (string field in new[] { "changes", "stock_ramps", "stock_materials" })
            {
                if (!root.TryGetProperty(field, out var records)) continue;
                foreach (var record in records.EnumerateArray())
                {
                    if (!record.TryGetProperty("key_groups", out var groups)) continue;
                    foreach (var group in groups.EnumerateArray())
                    {
                        Add(group, "key", KeyAction.Cycle);
                        if (group.TryGetProperty("states", out var states))
                            foreach (var state in states.EnumerateArray()) Add(state, "shortcut", KeyAction.SelectState);
                    }
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            labels.Clear();
        }
        return labels;
    }

    private sealed record Binding(string Chord, string Label, KeyAction Action, string[] Held, string[] Excluded)
    {
        internal KeyLocation? Location { get; set; }
        internal string? ActionId { get; set; }
        internal bool HasCustomExclusions { get; init; }

        private static readonly string[] Modifiers =
            ["Ctrl", "LCtrl", "RCtrl", "Alt", "LAlt", "RAlt", "Shift", "LShift", "RShift", "LWin", "RWin"];

        internal static bool IsModifier(string token) =>
            token.StartsWith("NO_", StringComparison.OrdinalIgnoreCase) || Modifiers.Contains(Key(token.ToUpperInvariant()));

        internal static Binding? From(string value, KeyAction action)
        {
            var held = new HashSet<string>();
            var excluded = new HashSet<string>();
            bool custom = false;
            foreach (var word in value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                string token = word.ToUpperInvariant();
                if (token == "NO_MODIFIERS") excluded.UnionWith(Modifiers);
                else if (token.StartsWith("NO_", StringComparison.Ordinal))
                {
                    custom = true;
                    excluded.Add(Key(token[3..]));
                }
                else held.Add(Key(token));
            }
            if (held.Count == 0 || held.Overlaps(excluded)) return null;
            var ordered = held.OrderBy(k =>
                {
                    int index = Array.IndexOf(Modifiers, k);
                    return index < 0 ? Modifiers.Length : index;
                })
                .ThenBy(k => k, StringComparer.Ordinal).ToArray();
            string label = string.Join(" + ", ordered);
            var blocked = excluded.Order(StringComparer.Ordinal).ToArray();
            return new(label + "|" + string.Join(" ", blocked), label, action, ordered, blocked) { HasCustomExclusions = custom };
        }

        // A bare key also fires with modifiers held. no_modifiers explicitly prevents that.
        internal bool Overlaps(Binding other) => FiresOn(other) || other.FiresOn(this);

        private bool FiresOn(Binding press)
        {
            bool Down(string key) => press.Held.Contains(key) || (key is "Ctrl" or "Alt" or "Shift"
                && (press.Held.Contains("L" + key) || press.Held.Contains("R" + key)));
            return Held.All(Down) && !Excluded.Any(Down);
        }

        private static string Key(string token)
        {
            if (token.StartsWith("VK_", StringComparison.Ordinal)) token = token[3..];
            if (token.StartsWith("0X", StringComparison.Ordinal)
                && byte.TryParse(token.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte code))
                token = code switch
                {
                    >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A => ((char)code).ToString(),
                    >= 0x70 and <= 0x87 => "F" + (code - 0x6F),
                    >= 0x60 and <= 0x69 => "NUMPAD" + (code - 0x60),
                    0x10 => "SHIFT", 0x11 => "CTRL", 0x12 => "ALT", 0x20 => "SPACE",
                    0x21 => "PGUP", 0x22 => "PGDN", _ => token,
                };
            return token switch
            {
                "CONTROL" or "CTRL" => "Ctrl", "LCONTROL" or "LCTRL" => "LCtrl", "RCONTROL" or "RCTRL" => "RCtrl",
                "SHIFT" => "Shift", "LSHIFT" => "LShift", "RSHIFT" => "RShift",
                "MENU" or "ALT" => "Alt", "LMENU" or "LALT" => "LAlt", "RMENU" or "RALT" => "RAlt",
                "LWIN" => "LWin", "RWIN" => "RWin", "RETURN" or "ENTER" => "Enter",
                "ESCAPE" or "ESC" => "Esc", "SPACE" => "Space", "DELETE" or "DEL" => "Delete",
                "PRIOR" or "PAGE_UP" or "PAGEUP" or "PGUP" => "PgUp",
                "NEXT" or "PAGE_DOWN" or "PAGEDOWN" or "PGDN" => "PgDn",
                "OEM_3" => "~", "OEM_4" => "[", "OEM_6" => "]", "OEM_1" or "SEMICOLON" => ";", "OEM_5" or "BACKSLASH" => "\\",
                "OEM_MINUS" or "MINUS" => "-", "OEM_PLUS" or "EQUALS" => "=", "OEM_2" or "SLASH" => "/",
                "OEM_PERIOD" or "PERIOD" => ".", "OEM_COMMA" or "COMMA" => ",", "OEM_7" or "QUOTE" => "'",
                _ => token,
            };
        }
    }
}
