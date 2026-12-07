using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace FuriganaReader.Core;

/// <summary>
/// One piece of an override line. Reading is null for context text (it gets its normal reading).
/// </summary>
public sealed record OverridePart(string Text, string? Reading);

/// <summary>An override found in a piece of text.</summary>
public readonly record struct OverrideMatch(int Index, int Length, OverridePart[] Parts);

/// <summary>One of the user's own entries, as shown in the My Dictionary window.</summary>
public sealed record UserEntryInfo(string Raw, string Match, OverridePart[] Parts, string? Meaning = null)
{
    // Examples: 狼の首輪  「おおかみ」の「くびわ」  = wolf's collar
    //           複製体  = replica (a meaning only, the reading stays as it is)
    public string Display =>
        Match +
        (Parts.Any(p => p.Reading != null)
            ? "  " + string.Concat(Parts.Select(p => p.Reading != null ? $"「{p.Reading}」" : p.Text))
            : string.Empty) +
        (string.IsNullOrEmpty(Meaning) ? string.Empty : "  = " + Meaning);
}

/// <summary>
/// Reading corrections. Two files are read: one shipped with the plugin and one for the user.
/// Line format: put the reading in [brackets] right after the kanji it belongs to, e.g.
///   八分儀[はちぶんぎ]
///   人気[ひとけ]のない
/// The whole line (without brackets) is the text to match, so extra words act as context.
/// An optional English meaning follows an equals sign, for words no dictionary has:
///   複製体[ふくせいたい] = replica; clone
/// Senses are separated with |. The user's file is normally edited through the My Dictionary window.
/// </summary>
public sealed class UserDictionary : IDisposable
{
    private const string ShippedFileName = "overrides.default.txt";
    private const string UserFileName = "overrides.user.txt";

    private static readonly string UserTemplate = string.Join(Environment.NewLine, new[]
    {
        "# Your own reading overrides. Lines starting with # are ignored.",
        "# You normally add and remove entries in the My Dictionary window, which edits this file.",
        "#",
        "# Format: put the reading in [brackets] right after the kanji it belongs to.",
        "# The whole line (without brackets) is the text to match, so extra words make an",
        "# entry apply only in that context. Examples:",
        "#",
        "#   八分儀[はちぶんぎ]         a name that is always read this way",
        "#   人気[ひとけ]のない場所      only applies when followed by のない場所",
        "#",
        "# A meaning can follow an equals sign. It is shown when you hover the word, before any",
        "# dictionary meaning. Separate several meanings with |:",
        "#",
        "#   複製体[ふくせいたい] = replica; clone",
        "",
    });

    private sealed class Entry
    {
        public string Raw = string.Empty;
        public string Match = string.Empty;
        public OverridePart[] Parts = Array.Empty<OverridePart>();
        public bool IsUser;
        public string? Meaning;
    }

    private sealed class Lookup
    {
        public readonly Dictionary<char, Entry[]> ByFirstChar = new();
        public readonly Dictionary<string, Entry> ByMeaningText = new(StringComparer.Ordinal);
        public int Count;
    }

    private readonly Action onChanged;
    private readonly CancellationTokenSource cts = new();
    private readonly object reloadLock = new();
    private volatile Lookup current = new();
    private DateTime userStamp = DateTime.MinValue;

    public string ShippedPath { get; }
    public string UserPath { get; }

    public int ShippedCount { get; private set; }
    public int UserCount { get; private set; }

    /// <summary>The user's entries in file order.</summary>
    public IReadOnlyList<UserEntryInfo> UserEntries { get; private set; } = Array.Empty<UserEntryInfo>();

    /// <summary>The entries shipped with the plugin, in file order (read only).</summary>
    public IReadOnlyList<UserEntryInfo> ShippedEntries { get; private set; } = Array.Empty<UserEntryInfo>();

    /// <summary>Lines that could not be understood, for display in the settings window.</summary>
    public IReadOnlyList<string> Problems { get; private set; } = Array.Empty<string>();

    public UserDictionary(Action onChanged)
    {
        this.onChanged = onChanged;

        var pluginDir = Plugin.PluginInterface.AssemblyLocation.Directory?.FullName ?? string.Empty;
        ShippedPath = Path.Combine(pluginDir, ShippedFileName);
        UserPath = Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), UserFileName);

        Reload();
        _ = Task.Run(WatchUserFile);
    }

    public void Dispose()
    {
        cts.Cancel();
    }

    /// <summary>
    /// Adds an entry such as "狼[おおかみ]の首輪[くびわ]" to the user's file.
    /// An existing entry with the same text is replaced.
    /// </summary>
    public bool AddUserEntry(string line, out string error)
    {
        error = string.Empty;

        line = line.Trim();
        var entry = ParseLine(line, true);
        if (entry == null)
        {
            error = "That entry is not valid.";
            return false;
        }

        try
        {
            lock (reloadLock)
            {
                EnsureUserFile();

                var kept = new List<string>();
                foreach (var existing in File.ReadAllLines(UserPath))
                {
                    var trimmed = existing.TrimStart('\uFEFF').Trim();
                    if (trimmed.Length > 0 && trimmed[0] != '#')
                    {
                        // Same text as the new entry: drop the old one, the new one replaces it.
                        var parsed = ParseLine(trimmed, true);
                        if (parsed != null && parsed.Match == entry.Match) continue;
                    }

                    kept.Add(existing);
                }

                kept.Add(line);
                WriteUserLines(kept);
                Reload();
            }

            return true;
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "[Furigana] could not add dictionary entry");
            error = "Could not save your dictionary file.";
            return false;
        }
    }

    /// <summary>Removes an entry from the user's file.</summary>
    public bool RemoveUserEntry(UserEntryInfo info)
    {
        try
        {
            lock (reloadLock)
            {
                EnsureUserFile();

                var kept = File.ReadAllLines(UserPath)
                    .Where(l => l.TrimStart('\uFEFF').Trim() != info.Raw)
                    .ToList();

                WriteUserLines(kept);
                Reload();
            }

            return true;
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "[Furigana] could not remove dictionary entry");
            return false;
        }
    }

    public void Reload()
    {
        lock (reloadLock)
        {
            var problems = new List<string>();
            var entries = new List<Entry>();
            int shipped;
            int user;
            DateTime stamp;

            try
            {
                shipped = LoadFile(ShippedPath, false, entries, problems);
                EnsureUserFile();
                user = LoadFile(UserPath, true, entries, problems);
                stamp = Stamp(UserPath);
            }
            catch (Exception ex)
            {
                // Probably the file was still being written. The watcher tries again.
                Plugin.Log.Warning($"[Furigana] could not read overrides, will retry: {ex.Message}");
                return;
            }

            ShippedCount = shipped;
            UserCount = user;
            userStamp = stamp;
            Problems = problems;
            UserEntries = entries
                .Where(e => e.IsUser)
                .Select(e => new UserEntryInfo(e.Raw, e.Match, e.Parts, e.Meaning))
                .ToList();
            ShippedEntries = entries
                .Where(e => !e.IsUser)
                .Select(e => new UserEntryInfo(e.Raw, e.Match, e.Parts, e.Meaning))
                .ToList();
            current = Build(entries);

            Plugin.Log.Information($"[Furigana] overrides loaded: {shipped} shipped, {user} yours");
            onChanged();
        }
    }

    /// <summary>
    /// A meaning written for this exact text, or null. FromUser is false for the shipped file.
    /// </summary>
    public string? GetMeaning(string? text, out bool fromUser)
    {
        fromUser = false;
        if (string.IsNullOrEmpty(text) || !current.ByMeaningText.TryGetValue(text, out var entry)) return null;

        fromUser = entry.IsUser;
        return entry.Meaning;
    }

    /// <summary>
    /// Finds overrides in the text. Scans left to right and always takes the longest entry
    /// that starts at a position, so matches never overlap.
    /// </summary>
    public IReadOnlyList<OverrideMatch> FindMatches(string text)
    {
        var lookup = current;
        if (lookup.Count == 0) return Array.Empty<OverrideMatch>();

        List<OverrideMatch>? result = null;
        var i = 0;
        while (i < text.Length)
        {
            if (lookup.ByFirstChar.TryGetValue(text[i], out var candidates))
            {
                Entry? found = null;
                foreach (var entry in candidates)
                {
                    if (string.CompareOrdinal(text, i, entry.Match, 0, entry.Match.Length) == 0)
                    {
                        found = entry;
                        break;
                    }
                }

                if (found != null)
                {
                    result ??= new List<OverrideMatch>();
                    result.Add(new OverrideMatch(i, found.Match.Length, found.Parts));
                    i += found.Match.Length;
                    continue;
                }
            }

            i++;
        }

        return result ?? (IReadOnlyList<OverrideMatch>)Array.Empty<OverrideMatch>();
    }

    private async Task WatchUserFile()
    {
        while (!cts.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(2000, cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            try
            {
                if (Stamp(UserPath) != userStamp) Reload();
            }
            catch (Exception ex)
            {
                Plugin.Log.Error(ex, "[Furigana] override watcher failed");
            }
        }
    }

    private static DateTime Stamp(string path) =>
        File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;

    private void EnsureUserFile()
    {
        if (File.Exists(UserPath)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(UserPath)!);
        File.WriteAllText(UserPath, UserTemplate, new UTF8Encoding(false));
    }

    private void WriteUserLines(List<string> lines)
    {
        var text = string.Join(Environment.NewLine, lines) + Environment.NewLine;
        File.WriteAllText(UserPath, text, new UTF8Encoding(false));
    }

    private static int LoadFile(string path, bool user, List<Entry> entries, List<string> problems)
    {
        if (!File.Exists(path)) return 0;

        var count = 0;
        var lineNumber = 0;
        foreach (var raw in File.ReadAllLines(path))
        {
            lineNumber++;
            var line = raw.TrimStart('\uFEFF').Trim();
            if (line.Length == 0 || line[0] == '#') continue;

            var entry = ParseLine(line, user);
            if (entry == null)
            {
                var source = user ? "Your file" : "Shipped file";
                problems.Add($"{source}, line {lineNumber}: could not read \"{line}\"");
                continue;
            }

            entries.Add(entry);
            count++;
        }

        return count;
    }

    // "人気[ひとけ]のない" -> parts: ("人気", "ひとけ"), ("のない", null). Match text: "人気のない".
    // "複製体[ふくせいたい] = replica" also has a meaning. A meaning without readings is allowed too
    // ("複製体 = replica"): the word then keeps its normal reading and only the meaning is added.
    private static Entry? ParseLine(string line, bool user)
    {
        var raw = line;
        string? meaning = null;
        var eq = line.IndexOf('=');
        if (eq >= 0)
        {
            meaning = line[(eq + 1)..].Trim();
            line = line[..eq].Trim();
            if (meaning.Length == 0) meaning = null;
            if (line.Length == 0) return null;
        }

        var parts = new List<OverridePart>();
        var plain = new StringBuilder();
        var hasReading = false;
        var i = 0;

        while (i < line.Length)
        {
            var c = line[i];
            if (c != '[')
            {
                plain.Append(c);
                i++;
                continue;
            }

            var close = line.IndexOf(']', i + 1);
            if (close < 0) return null;

            var reading = TextUtil.ToHiragana(line.Substring(i + 1, close - i - 1).Trim());
            if (reading.Length == 0) return null;

            // The reading belongs to the run of kanji just before the bracket.
            var before = plain.ToString();
            var k = before.Length;
            while (k > 0 && TextUtil.IsKanji(before[k - 1])) k--;
            if (k == before.Length) return null; // no kanji before the bracket

            if (k > 0) parts.Add(new OverridePart(before[..k], null));
            parts.Add(new OverridePart(before[k..], reading));
            plain.Clear();
            hasReading = true;
            i = close + 1;
        }

        if (plain.Length > 0) parts.Add(new OverridePart(plain.ToString(), null));
        if (!hasReading && meaning == null) return null;

        return new Entry
        {
            Raw = raw,
            Meaning = meaning,
            Match = string.Concat(parts.Select(p => p.Text)),
            Parts = parts.ToArray(),
            IsUser = user,
        };
    }

    private static Lookup Build(List<Entry> entries)
    {
        var lookup = new Lookup { Count = entries.Count };

        // Meanings by the text they are for. The user's entry wins over the shipped one.
        foreach (var e in entries.Where(e => e.Meaning != null).OrderBy(e => e.IsUser))
            lookup.ByMeaningText[e.Match] = e;

        // Entries that only add a meaning do not change readings.
        foreach (var group in entries.Where(e => e.Parts.Any(p => p.Reading != null)).GroupBy(e => e.Match[0]))
        {
            // Longest first so the most specific entry wins. On a tie the user's entry wins.
            lookup.ByFirstChar[group.Key] = group
                .OrderByDescending(e => e.Match.Length)
                .ThenByDescending(e => e.IsUser)
                .ToArray();
        }

        return lookup;
    }
}
