using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace FuriganaReader.Core;

/// <summary>An example sentence for a kanji, with the word in it that uses the kanji.</summary>
public sealed record KanjiExample(string Japanese, string English, string Word, string WordReading);

/// <summary>
/// A part kanji are drawn from (亻 person, 木 tree), from KRADFILE. Key is the part as KRADFILE
/// writes it; Shown is how it is drawn (two parts are beyond what ImGui fonts can hold, so they are
/// drawn as a look-alike). Index is its place in the list of parts, by stroke count.
/// </summary>
public sealed record KanjiPart(string Key, char Shown, int Strokes, string Meaning, int Index)
{
    /// <summary>The part as text, to draw it.</summary>
    public string Text { get; } = Shown.ToString();
}

/// <summary>One JLPT kanji. Level is 5 (N5) to 1 (N1); Index is its place in that level, from 0.</summary>
public sealed record KanjiInfo(
    char Kanji, int Level, int Index, string[] On, string[] Kun, string[] Meanings, KanjiExample[] Examples);

/// <summary>
/// The JLPT kanji lists for the Kanji List window, from Data/kanji.tsv.br (built by
/// Tools/make_kanji.py). Levels from Jonathan Waller's JLPT lists, readings and meanings from
/// KANJIDIC2 (EDRDG, CC BY-SA 4.0), example sentences from Tatoeba (CC BY 2.0 FR) through JMdict,
/// parts from KRADFILE (EDRDG, CC BY-SA) in Data/parts.tsv.br.
/// Loaded in the background the first time it is needed.
/// </summary>
public sealed class KanjiData
{
    private readonly Dictionary<int, List<KanjiInfo>> byLevel = new();
    private readonly Dictionary<char, KanjiInfo> byKanji = new();
    private readonly Dictionary<char, KanjiPart[]> partsOf = new();
    private readonly List<KanjiPart> parts = new();
    private Task? loading;

    public bool Ready { get; private set; }

    /// <summary>
    /// ImGui glyph ranges (pairs, ending in 0) covering every character the window can show: the
    /// kanji, the example sentences, kana, Latin text and punctuation. Fonts are built only for these.
    /// </summary>
    public ushort[] GlyphRanges { get; private set; } = Array.Empty<ushort>();
    public string? Error { get; private set; }

    /// <summary>Starts loading if that has not happened yet.</summary>
    public void EnsureLoading() => loading ??= Task.Run(Load);

    public IReadOnlyList<KanjiInfo> Level(int level) =>
        byLevel.TryGetValue(level, out var list) ? list : Array.Empty<KanjiInfo>();

    public KanjiInfo? Find(char kanji) => byKanji.TryGetValue(kanji, out var info) ? info : null;

    /// <summary>Every part used by the JLPT kanji, by stroke count.</summary>
    public IReadOnlyList<KanjiPart> Parts => parts;

    /// <summary>The parts a kanji is drawn from (empty if unknown).</summary>
    public KanjiPart[] PartsOf(char kanji) => partsOf.TryGetValue(kanji, out var p) ? p : Array.Empty<KanjiPart>();

    public IEnumerable<KanjiInfo> All
    {
        get
        {
            for (var level = 5; level >= 1; level--)
                foreach (var k in Level(level))
                    yield return k;
        }
    }

    private void Load()
    {
        try
        {
            using var reader = DataFiles.OpenText("kanji.tsv");

            var chars = new HashSet<char>();
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                if (line.Length == 0 || line[0] == '#') continue;
                foreach (var ch in line) chars.Add(ch);

                var f = line.Split('\t');
                if (f.Length < 6 || f[0].Length != 1 || !int.TryParse(f[1], out var level)) continue;

                if (!byLevel.TryGetValue(level, out var list))
                    byLevel[level] = list = new List<KanjiInfo>();

                var examples = new List<KanjiExample>();
                foreach (var ex in f[5].Split('\x1e', StringSplitOptions.RemoveEmptyEntries))
                {
                    var p = ex.Split('\x1f');
                    if (p.Length >= 4) examples.Add(new KanjiExample(p[0], p[1], p[2], p[3]));
                }

                var info = new KanjiInfo(
                    f[0][0], level, list.Count,
                    Split(f[2], ','), Split(f[3], ','), Split(f[4], '|'),
                    examples.ToArray());

                list.Add(info);
                byKanji.TryAdd(info.Kanji, info);
            }

            try
            {
                LoadParts(chars);
            }
            catch (Exception ex)
            {
                Plugin.Log.Error(ex, "[Furigana] could not load the kanji parts"); // the list still works without them
            }
            GlyphRanges = BuildRanges(chars);
            Ready = true;
            Plugin.Log.Information("[Furigana] loaded {Count} JLPT kanji", byKanji.Count);
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            Plugin.Log.Error(ex, "[Furigana] could not load the kanji list");
        }
    }

    // Data/parts.tsv: "P" lines list the parts, "K" lines the parts of each kanji (built by Tools/make_parts.py).
    private void LoadParts(HashSet<char> chars)
    {
        using var reader = DataFiles.OpenText("parts.tsv");
        var byKey = new Dictionary<string, KanjiPart>();
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            var f = line.Split('\t');
            if (f[0] == "P" && f.Length >= 5 && f[2].Length == 1 && int.TryParse(f[3], out var strokes))
            {
                var part = new KanjiPart(f[1], f[2][0], strokes, f[4], parts.Count);
                parts.Add(part);
                byKey[part.Key] = part;
                chars.Add(part.Shown);
            }
            else if (f[0] == "K" && f.Length >= 3 && f[1].Length == 1)
            {
                var list = new List<KanjiPart>();
                var e = System.Globalization.StringInfo.GetTextElementEnumerator(f[2]);
                while (e.MoveNext())
                    if (byKey.TryGetValue(e.GetTextElement(), out var part)) list.Add(part);
                partsOf[f[1][0]] = list.ToArray();
            }
        }
    }

    private static ushort[] BuildRanges(HashSet<char> chars)
    {
        void AddRange(int from, int to)
        {
            for (var c = from; c <= to; c++) chars.Add((char)c);
        }

        AddRange(0x20, 0x7E);     // Latin
        AddRange(0xA0, 0xFF);
        AddRange(0x2000, 0x206F); // punctuation
        AddRange(0x3000, 0x30FF); // Japanese punctuation, hiragana, katakana
        AddRange(0xFF00, 0xFFEF); // full-width forms

        var sorted = chars.Where(c => c >= 0x20 && !char.IsSurrogate(c)).OrderBy(c => c).ToList();
        var ranges = new List<ushort>();
        for (var i = 0; i < sorted.Count; i++)
        {
            var start = sorted[i];
            var end = start;
            while (i + 1 < sorted.Count && sorted[i + 1] == end + 1) end = sorted[++i];
            ranges.Add(start);
            ranges.Add(end);
        }

        ranges.Add(0);
        return ranges.ToArray();
    }

    private static string[] Split(string s, char separator) =>
        s.Length == 0 ? Array.Empty<string>() : s.Split(separator);
}
