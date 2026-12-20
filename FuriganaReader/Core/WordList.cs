using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace FuriganaReader.Core;

/// <summary>A word of the JLPT lists, for the Words window.</summary>
public sealed record WordInfo(
    int Level, string Kana, string Kanji, bool UsuallyKana, string PartOfSpeech, string[] Senses, string Romaji)
{
    /// <summary>
    /// The word's main meaning, the one a learner is taught first: the first English word of its
    /// first sense (the word list puts the sense the JLPT lists teach first). The other senses are
    /// kept for searching in English.
    /// </summary>
    public string Meaning { get; } = Senses.Length == 0 ? string.Empty : Senses[0].Split("; ")[0];

    /// <summary>The word as saved when learned: its kana, and its kanji after a | if it has one.</summary>
    public string Key { get; } = Kanji.Length > 0 ? Kana + "|" + Kanji : Kana;

    /// <summary>The kanji spelling's characters, each as a string, to draw them one at a time.</summary>
    public string[] KanjiChars { get; } = Kanji.Select(c => c.ToString()).ToArray();

    /// <summary>The word in hiragana, for sorting in kana order (あいうえお).</summary>
    public string SortKana { get; } = Core.Kana.ToHiragana(Kana);

    /// <summary>
    /// For a number word, its value (いち and ひとつ 1, じゅう 10, まん 10,000), so numbers can be
    /// listed in counting order; null for other words.
    /// </summary>
    public double? NumberValue => PartOfSpeech == "number" ? WordList.ParseNumber(Kanji) : null;

    /// <summary>A native Japanese number (ひとつ, ふたつ … とお), listed after the いち, に, さん ones.</summary>
    public bool NativeNumber => Kanji.EndsWith('つ') || Kana == "とお";

    /// <summary>For an adjective: true for an i-adjective (青い), false for a na-adjective (静か).</summary>
    public bool IsIAdjective => PartOfSpeech == "i-adjective";

    /// <summary>The word's category in the Words window's filter (see <see cref="WordList.Categories"/>).</summary>
    public string Category => PartOfSpeech switch
    {
        "noun" => "Nouns",
        "verb" or "suru verb" or "auxiliary verb" or "auxiliary" => "Verbs",
        "i-adjective" or "na-adjective" or "adjective" => "Adjectives",
        "pre-noun" => "Pre-nouns",
        "adverb" => "Adverbs",
        "pronoun" => "Pronouns",
        "expression" => "Expressions",
        "conjunction" => "Conjunctions",
        "interjection" => "Interjections",
        "number" => "Numbers",
        "counter" => "Counters",
        "prefix" => "Prefixes",
        "suffix" => "Suffixes",
        "particle" or "copula" => "Particles",
        _ => "Nouns",
    };
}

/// <summary>
/// The JLPT vocabulary (N5 to N1) from Data/words.tsv.gz, built by Tools/make_words.py from
/// JMdict and Jonathan Waller's JLPT lists. Loaded in the background the first time it is needed.
/// </summary>
public sealed class WordList
{
    private readonly Dictionary<int, List<WordInfo>> byLevel = new();
    private Task? loading;

    /// <summary>The categories of the filter, in the order shown.</summary>
    public static readonly string[] Categories =
    [
        "Nouns", "Verbs", "Adjectives", "Adverbs", "Pronouns", "Pre-nouns", "Expressions",
        "Conjunctions", "Interjections", "Numbers", "Counters", "Prefixes", "Suffixes", "Particles",
    ];

    public bool Ready { get; private set; }
    public string? Error { get; private set; }

    /// <summary>ImGui glyph ranges (pairs, ending in 0) for every character the words use.</summary>
    public ushort[] GlyphRanges { get; private set; } = Array.Empty<ushort>();

    public void EnsureLoading() => loading ??= Task.Run(Load);

    /// <summary>The value of a number written in kanji (一つ 1, 十 10, 三百 300, 万 10,000, 分 0.1); null if it is not one.</summary>
    public static double? ParseNumber(string text)
    {
        text = text.TrimEnd('つ');
        if (text.Length == 0) return null;
        if (text == "分") return 0.1;
        const string digits = "〇一二三四五六七八九";
        double total = 0, section = 0, digit = -1;
        foreach (var ch in text)
        {
            var d = digits.IndexOf(ch);
            if (d >= 0) { digit = d; continue; }
            var unit = ch switch { '十' => 10, '百' => 100, '千' => 1000, _ => 0 };
            if (unit > 0) { section += (digit < 0 ? 1 : digit) * unit; digit = -1; continue; }
            var big = ch switch { '万' => 1e4, '億' => 1e8, '兆' => 1e12, _ => 0 };
            if (big > 0)
            {
                var multiplier = section + (digit < 0 ? 0 : digit);
                total += (multiplier == 0 ? 1 : multiplier) * big;  // 万 alone is 10,000
                section = 0;
                digit = -1;
                continue;
            }
            return null;
        }
        return total + section + (digit < 0 ? 0 : digit);
    }

    public IReadOnlyList<WordInfo> Level(int level) =>
        byLevel.TryGetValue(level, out var list) ? list : Array.Empty<WordInfo>();

    public IEnumerable<WordInfo> All => new[] { 5, 4, 3, 2, 1 }.SelectMany(Level);

    public int Count => byLevel.Values.Sum(l => l.Count);

    /// <summary>
    /// Words matching a search in kana (either script), romaji, kanji or English, best matches
    /// first: an exact kana or romaji match, then words starting with it, then the rest; easier
    /// levels first within each.
    /// </summary>
    public List<WordInfo> Search(string query, int limit = 400)
    {
        var q = query.Trim().ToLowerInvariant();
        if (q.Length == 0) return new List<WordInfo>();
        var hira = Kana.ToHiragana(q);
        var english = q.Length >= 2 && q.All(c => c < 0x80);

        int Rank(WordInfo w)
        {
            var kana = Kana.ToHiragana(w.Kana);
            if (kana == hira || w.Romaji == q || w.Kanji == q) return 0;
            if (kana.StartsWith(hira, StringComparison.Ordinal) || w.Romaji.StartsWith(q, StringComparison.Ordinal)) return 1;
            if (kana.Contains(hira, StringComparison.Ordinal) || (w.Kanji.Length > 0 && w.Kanji.Contains(q, StringComparison.Ordinal))) return 2;
            if (english && w.Senses.Any(s => s.Contains(q, StringComparison.OrdinalIgnoreCase))) return 3;
            return -1;
        }

        return All.Select(w => (w, rank: Rank(w)))
                  .Where(x => x.rank >= 0)
                  .OrderBy(x => x.rank).ThenByDescending(x => x.w.Level)
                  .Take(limit).Select(x => x.w).ToList();
    }

    private void Load()
    {
        try
        {
            using var reader = DataFiles.OpenText("words.tsv");

            var chars = new SortedSet<char>();
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                if (line.Length == 0 || line[0] == '#') continue;
                var f = line.Split('\t');
                if (f.Length < 6 || !int.TryParse(f[0], out var level)) continue;
                foreach (var ch in f[1] + f[2]) chars.Add(ch);

                if (!byLevel.TryGetValue(level, out var list))
                    byLevel[level] = list = new List<WordInfo>();
                list.Add(new WordInfo(level, f[1], f[2], f[3] == "1", f[4],
                    f[5].Split('|', StringSplitOptions.RemoveEmptyEntries), Kana.Romanize(f[1])));
            }

            // Latin text and punctuation, all kana, and the words' kanji.
            var ranges = new List<ushort> { 0x20, 0x7E, 0xA0, 0x17F, 0x2010, 0x2027, 0x3000, 0x30FF, 0xFF01, 0xFF5E };
            foreach (var ch in chars.Where(c => c > 0x30FF && (c < 0xFF01 || c > 0xFF5E)))
            {
                ranges.Add(ch);
                ranges.Add(ch);
            }
            ranges.Add(0);
            GlyphRanges = ranges.ToArray();

            Ready = true;
            Plugin.Log.Information("[Furigana] loaded {Count} JLPT words", byLevel.Values.Sum(l => l.Count));
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            Plugin.Log.Error(ex, "[Furigana] could not load the word list");
        }
    }
}
