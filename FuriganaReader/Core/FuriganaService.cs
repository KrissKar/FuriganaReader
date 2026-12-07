using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using NMeCab.Specialized;

namespace FuriganaReader.Core;

/// <summary>
/// One piece of a sentence. If Ruby is not null, it is the hiragana reading of Body.
/// Prefix and Tail are kana that sit around the kanji (okurigana) and get no ruby.
/// SpaceBefore is true when the original text had whitespace before this token.
/// </summary>
public sealed record Token(string Prefix, string Body, string? Ruby, string Tail, bool SpaceBefore = false)
{
    public string Surface => Prefix + Body + Tail;

    /// <summary>Dictionary form of the word this token belongs to (受けた -> 受ける), for meanings.</summary>
    public string? Lemma { get; init; }

    /// <summary>Hiragana reading of the whole word as it appears in the text.</summary>
    public string? WordReading { get; init; }

    /// <summary>Tokens with the same group are parts of one word (a word split at its inner kana).</summary>
    public int Group { get; init; } = -1;

    public string Display => Ruby == null ? Surface : $"{Prefix}{Body}[{Ruby}]{Tail}";
}

public sealed class FuriganaService : IDisposable
{
    private readonly ConcurrentDictionary<string, Token[]> cache = new();
    private readonly ConcurrentDictionary<string, byte> pending = new();
    private MeCabIpaDicTagger? tagger;
    private volatile bool disposed;

    /// <summary>Reading corrections from the shipped and user override files.</summary>
    public UserDictionary Overrides { get; }

    /// <summary>Completes when dictionary loading has finished (successfully or not).</summary>
    public Task LoadTask { get; }

    public bool Ready => tagger != null;

    public string? Error { get; private set; }

    public FuriganaService()
    {
        // When the override files change, forget old results so the new readings show up.
        Overrides = new UserDictionary(ClearCache);

        // Loading the dictionary takes a moment, so never do it on the game thread.
        LoadTask = Task.Run(Load);
    }

    public void ClearCache() => cache.Clear();

    private void Load()
    {
        try
        {
            var dir = FindDictionaryDir();
            Plugin.Log.Information($"[Furigana] dictionary dir: {dir ?? "(default)"}");

            tagger = dir == null ? MeCabIpaDicTagger.Create() : MeCabIpaDicTagger.Create(dir);

            Plugin.Log.Information("[Furigana] dictionary loaded");
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            Plugin.Log.Error(ex, "[Furigana] failed to load dictionary");
        }
    }

    // The IPADIC package copies its files next to our DLL. Find them by looking for char.bin.
    private static string? FindDictionaryDir()
    {
        var root = Plugin.PluginInterface.AssemblyLocation.Directory;
        if (root == null) return null;

        var hit = root.EnumerateFiles("char.bin", SearchOption.AllDirectories).FirstOrDefault();
        return hit?.DirectoryName;
    }

    /// <summary>
    /// Returns the result if this text has already been analyzed. Never does any work, so it is
    /// safe to call every frame on the game thread.
    /// </summary>
    public bool TryGetCached(string text, out Token[] tokens)
    {
        if (cache.TryGetValue(text, out var hit))
        {
            tokens = hit;
            return true;
        }

        tokens = Array.Empty<Token>();
        return false;
    }

    /// <summary>Analyzes the text on a background thread. Check TryGetCached for the result.</summary>
    public void Request(string text)
    {
        if (disposed || Error != null || cache.ContainsKey(text)) return;
        if (!pending.TryAdd(text, 0)) return;

        _ = Task.Run(async () =>
        {
            try
            {
                await LoadTask.ConfigureAwait(false);
                Analyze(text);
            }
            catch (Exception ex)
            {
                Plugin.Log.Error(ex, "[Furigana] background analysis failed");
            }
            finally
            {
                pending.TryRemove(text, out _);
            }
        });
    }

    /// <summary>Safe to call from any thread. Returns an empty array if the dictionary is not available.</summary>
    public Token[] Analyze(string text)
    {
        if (cache.TryGetValue(text, out var hit)) return hit;

        var t = tagger;
        if (t == null || disposed) return Array.Empty<Token>();

        var tokens = new List<Token>();

        // Each line is its own sentence, so a quest title does not confuse the readings of its objective.
        foreach (var line in text.Split('\n'))
            AnalyzeLine(t, WithoutIcons(line), tokens);

        AddSpacing(text, tokens);

        var result = tokens.ToArray();
        if (cache.Count > 5000) cache.Clear();
        cache[text] = result;
        return result;
    }

    // The game's icon glyphs (private use characters) mean nothing to the dictionary. A space in their
    // place keeps the words on either side apart; the tokenizer drops spaces.
    private static bool IsIcon(char ch) => ch >= '\uE000' && ch <= '\uF8FF';

    private static string WithoutIcons(string line)
    {
        if (!HasIcon(line)) return line;

        var chars = line.ToCharArray();
        for (var k = 0; k < chars.Length; k++)
            if (IsIcon(chars[k])) chars[k] = ' ';
        return new string(chars);
    }

    private static bool HasIcon(string line)
    {
        foreach (var ch in line)
            if (IsIcon(ch)) return true;
        return false;
    }

    private void AnalyzeLine(MeCabIpaDicTagger t, string line, List<Token> tokens)
    {
        if (line.Length == 0) return;

        // Overrides first. Text between overrides goes to the dictionary as usual.
        var segmentStart = 0;
        foreach (var match in Overrides.FindMatches(line))
        {
            AddAnalyzed(t, line[segmentStart..match.Index], tokens);

            // The parts with readings form one word, named after the whole entry, so a meaning written
            // for the entry is found when any of its kanji is hovered.
            var matchText = line.Substring(match.Index, match.Length);
            var group = tokens.Count;
            foreach (var part in match.Parts)
            {
                if (part.Reading == null)
                    AddAnalyzed(t, part.Text, tokens); // context text keeps its normal reading
                else
                    tokens.Add(new Token(string.Empty, part.Text, part.Reading, string.Empty)
                    {
                        Lemma = matchText,
                        WordReading = part.Reading,
                        Group = group,
                    });
            }

            segmentStart = match.Index + match.Length;
        }

        AddAnalyzed(t, line[segmentStart..], tokens);
    }

    private static void AddAnalyzed(MeCabIpaDicTagger tagger, string text, List<Token> output)
    {
        if (text.Length == 0) return;

        foreach (var node in tagger.Parse(text))
            AddTokens(MakeToken(node), output);
    }

    // The tokenizer drops whitespace. Work out where the original text had some,
    // so the popup can show a gap there.
    private static void AddSpacing(string text, List<Token> tokens)
    {
        var pos = 0;
        for (var i = 0; i < tokens.Count; i++)
        {
            var surface = tokens[i].Surface;
            if (surface.Length == 0) continue;

            var start = text.IndexOf(surface, pos, StringComparison.Ordinal);
            if (start < pos) continue;

            if (start > pos) tokens[i] = tokens[i] with { SpaceBefore = true };
            pos = start + surface.Length;
        }
    }

    // A word with kana in the middle (呼び鈴, 取り消し) is split at that kana, so each kanji run gets
    // its own reading and the kana in between gets none: 呼[よ]び鈴[りん] instead of one reading
    // across the whole word.
    private static void AddTokens(Token token, List<Token> output)
    {
        token = token with { Group = output.Count };

        if (token.Ruby == null || !HasInnerKana(token.Body))
        {
            output.Add(token);
            return;
        }

        var parts = SplitAtKana(token.Body, token.Ruby);
        if (parts == null)
        {
            output.Add(token); // the reading does not line up with the kana: keep it whole
            return;
        }

        for (var i = 0; i < parts.Count; i++)
        {
            var (text, ruby) = parts[i];
            var prefix = i == 0 ? token.Prefix : string.Empty;
            var tail = i == parts.Count - 1 ? token.Tail : string.Empty;
            var space = i == 0 && token.SpaceBefore;
            output.Add(new Token(prefix, text, ruby, tail, space)
            {
                Lemma = token.Lemma,
                WordReading = token.WordReading,
                Group = token.Group,
            });
        }
    }

    private static bool HasInnerKana(string body)
    {
        for (var i = 1; i < body.Length - 1; i++)
            if (TextUtil.IsKana(body[i]))
                return true;
        return false;
    }

    // Splits a word into runs of kanji and runs of kana and matches them against the reading:
    // every kana run must appear in the reading as it is, every kanji run takes what lies between.
    // Returns null when that is not possible.
    private static List<(string Text, string? Ruby)>? SplitAtKana(string body, string reading)
    {
        var runs = new List<(string Text, bool Kana)>();
        var start = 0;
        while (start < body.Length)
        {
            var kana = TextUtil.IsKana(body[start]);
            var end = start;
            while (end < body.Length && TextUtil.IsKana(body[end]) == kana) end++;
            runs.Add((body[start..end], kana));
            start = end;
        }

        var pattern = new StringBuilder("^");
        foreach (var (text, kana) in runs)
            pattern.Append(kana ? Regex.Escape(TextUtil.ToHiragana(text)) : "(.+?)");
        pattern.Append('$');

        var match = Regex.Match(reading, pattern.ToString());
        if (!match.Success) return null;

        var result = new List<(string Text, string? Ruby)>();
        var group = 1;
        foreach (var (text, kana) in runs)
            result.Add(kana ? (text, null) : (text, match.Groups[group++].Value));

        return result;
    }

    private static Token MakeToken(MeCabIpaDicNode node)
    {
        var surface = node.Surface ?? string.Empty;

        if (!TextUtil.HasKanji(surface))
            return new Token(string.Empty, surface, null, string.Empty);

        var lemma = node.OriginalForm;
        if (string.IsNullOrEmpty(lemma) || lemma == "*") lemma = surface;

        var reading = node.Reading;
        if (string.IsNullOrEmpty(reading) || reading == "*")
            return new Token(string.Empty, surface, null, string.Empty) { Lemma = lemma };

        var hiragana = TextUtil.ToHiragana(reading);
        return Align(surface, hiragana) with { Lemma = lemma, WordReading = hiragana };
    }

    // Example: surface "食べる", reading "たべる" -> Body "食", Ruby "た", Tail "べる".
    private static Token Align(string surface, string reading)
    {
        var ps = 0;
        var pr = 0;
        while (ps < surface.Length - 1 && pr < reading.Length - 1
               && TextUtil.IsKana(surface[ps])
               && TextUtil.ToHiragana(surface[ps]) == reading[pr])
        {
            ps++;
            pr++;
        }

        var es = surface.Length;
        var er = reading.Length;
        while (es - 1 > ps && er - 1 > pr
               && TextUtil.IsKana(surface[es - 1])
               && TextUtil.ToHiragana(surface[es - 1]) == reading[er - 1])
        {
            es--;
            er--;
        }

        return new Token(surface[..ps], surface[ps..es], reading[pr..er], surface[es..]);
    }

    public void Dispose()
    {
        disposed = true;
        Overrides.Dispose();
        tagger?.Dispose();
    }
}
