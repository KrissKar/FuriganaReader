using System.Collections.Generic;
using System.Linq;

namespace FuriganaReader.Core;

/// <summary>
/// The kanji the user has marked as learned in the Kanji List window. A word's reading is hidden
/// only when every kanji in it is learned (魔導 keeps まどう until both 魔 and 導 are learned).
/// Saved in the configuration as one string of characters.
/// </summary>
public sealed class KnownKanji
{
    private readonly Configuration config;
    private readonly HashSet<char> learned;

    /// <summary>Goes up every time the set changes, so caches built from it know to rebuild.</summary>
    public int Version { get; private set; }

    public int Count => learned.Count;

    public KnownKanji(Configuration config)
    {
        this.config = config;
        learned = new HashSet<char>(config.LearnedKanji ?? string.Empty);
    }

    public bool IsLearned(char kanji) => learned.Contains(kanji);

    public void Set(char kanji, bool isLearned)
    {
        var changed = isLearned ? learned.Add(kanji) : learned.Remove(kanji);
        if (changed) Save();
    }

    public void SetMany(IEnumerable<char> kanji, bool isLearned)
    {
        var changed = false;
        foreach (var k in kanji)
            changed |= isLearned ? learned.Add(k) : learned.Remove(k);
        if (changed) Save();
    }

    /// <summary>
    /// For each token, whether its reading should be hidden: every kanji of the word it belongs to
    /// (tokens sharing a Group are one word) is learned. Null when nothing is hidden.
    /// </summary>
    public bool[]? HiddenTokens(Token[] tokens)
    {
        if (learned.Count == 0) return null;

        // A word is known until one of its kanji is not.
        var wordKnown = new Dictionary<int, bool>();
        for (var i = 0; i < tokens.Length; i++)
        {
            var t = tokens[i];
            if (t.Ruby == null) continue;

            var key = t.Group >= 0 ? t.Group : -1 - i;
            var known = AllKanjiLearned(t.Body);
            wordKnown[key] = wordKnown.TryGetValue(key, out var before) ? before && known : known;
        }

        bool[]? hidden = null;
        for (var i = 0; i < tokens.Length; i++)
        {
            var t = tokens[i];
            if (t.Ruby == null) continue;

            var key = t.Group >= 0 ? t.Group : -1 - i;
            if (!wordKnown[key]) continue;

            hidden ??= new bool[tokens.Length];
            hidden[i] = true;
        }

        return hidden;
    }

    private bool AllKanjiLearned(string text)
    {
        var any = false;
        foreach (var ch in text)
        {
            if (!TextUtil.IsKanji(ch) || ch == '々' || ch == '〆') continue; // marks, not kanji to learn
            if (!learned.Contains(ch)) return false;
            any = true;
        }

        return any;
    }

    private void Save()
    {
        Version++;
        config.LearnedKanji = new string(learned.OrderBy(c => c).ToArray());
        config.Save();
    }
}
