using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading.Tasks;

namespace FuriganaReader.Core;

/// <summary>The senses of a word and where they come from ("JMdict" or "Wiktionary").</summary>
public sealed record Meaning(string[] Senses, string Source);

/// <summary>
/// English meanings of Japanese words, from JMdict (Electronic Dictionary Research and Development
/// Group) with gaps filled from English Wiktionary, both CC BY-SA. The data ships as
/// Data/meanings.tsv.gz (built by Tools/make_meanings.py): one line per entry with its kanji
/// spellings, kana readings, a "common word" flag, its first few senses and its source.
///
/// Loaded once in the background. Lines are kept as they are and only split when looked up.
/// </summary>
public sealed class Meanings
{
    private readonly List<string> lines = new();
    private readonly Dictionary<string, List<int>> byKanji = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Meaning?> cache = new(StringComparer.Ordinal);

    public bool Ready { get; private set; }
    public string? Error { get; private set; }

    public Meanings()
    {
        _ = Task.Run(Load);
    }

    private void Load()
    {
        try
        {
            var dir = Plugin.PluginInterface.AssemblyLocation.Directory?.FullName ?? string.Empty;
            var path = Path.Combine(dir, "Data", "meanings.tsv.gz");

            using var file = File.OpenRead(path);
            using var gzip = new GZipStream(file, CompressionMode.Decompress);
            using var reader = new StreamReader(gzip, Encoding.UTF8);

            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                if (line.Length == 0 || line[0] == '#') continue;

                var tab = line.IndexOf('\t');
                if (tab <= 0) continue;

                var index = lines.Count;
                lines.Add(line);

                foreach (var kanji in line.AsSpan(0, tab).ToString().Split('|'))
                {
                    if (!byKanji.TryGetValue(kanji, out var list))
                        byKanji[kanji] = list = new List<int>(1);
                    list.Add(index);
                }
            }

            Ready = true;
            Plugin.Log.Information("[Furigana] loaded {Count} dictionary meanings", lines.Count);
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            Plugin.Log.Error(ex, "[Furigana] could not load the meanings dictionary");
        }
    }

    /// <summary>True when the dictionary has an entry written exactly like this.</summary>
    public bool Contains(string form) => Ready && byKanji.ContainsKey(form);

    /// <summary>
    /// The senses of a word (each one a few English glosses), or null when it is not in the dictionary.
    /// The dictionary form is tried first, then the word as written. Among several entries, one whose
    /// reading matches and that is a common word wins. Main thread only.
    /// </summary>
    public Meaning? Lookup(string? lemma, string surface, string? reading)
    {
        if (!Ready) return null;

        var key = $"{lemma}\u0001{surface}\u0001{reading}";
        if (cache.TryGetValue(key, out var cached)) return cached;

        string[]? best = null;
        var bestScore = -1;
        var seen = new HashSet<int>();

        foreach (var form in new[] { lemma, surface })
        {
            if (string.IsNullOrEmpty(form) || !byKanji.TryGetValue(form, out var list)) continue;

            foreach (var index in list)
            {
                if (!seen.Add(index)) continue;

                var cols = lines[index].Split('\t');
                if (cols.Length < 4) continue;

                var score = 0;
                if (form == lemma) score += 4;
                if (cols[2] == "1") score += 1;
                if (reading != null)
                {
                    foreach (var kana in cols[1].Split('|'))
                    {
                        if (TextUtil.ToHiragana(kana) == reading)
                        {
                            score += 2;
                            break;
                        }
                    }
                }

                if (score > bestScore)
                {
                    bestScore = score;
                    best = cols;
                }
            }

            if (best != null) break; // the dictionary form had an entry: do not fall back to the surface
        }

        var result = best == null
            ? null
            : new Meaning(best[3].Split('|'), best.Length > 4 && best[4] == "W" ? "Wiktionary" : "JMdict");
        if (cache.Count > 2000) cache.Clear();
        cache[key] = result;
        return result;
    }
}
