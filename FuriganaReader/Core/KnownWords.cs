using System;
using System.Collections.Generic;
using System.Linq;

namespace FuriganaReader.Core;

/// <summary>
/// The vocabulary words the user has marked as learned in the Vocabulary window. Saved in the
/// configuration, one word per line (its kana and kanji, see <see cref="WordInfo.Key"/>).
/// </summary>
public sealed class KnownWords
{
    private readonly Configuration config;
    private readonly HashSet<string> learned;

    /// <summary>Goes up every time the set changes, so caches built from it know to rebuild.</summary>
    public int Version { get; private set; }

    public KnownWords(Configuration config)
    {
        this.config = config;
        learned = new HashSet<string>(
            (config.LearnedWords ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);
    }

    public bool IsLearned(WordInfo word) => learned.Contains(word.Key);

    public void Set(WordInfo word, bool isLearned)
    {
        var changed = isLearned ? learned.Add(word.Key) : learned.Remove(word.Key);
        if (changed) Save();
    }

    public void SetMany(IEnumerable<WordInfo> words, bool isLearned)
    {
        var changed = false;
        foreach (var w in words)
            changed |= isLearned ? learned.Add(w.Key) : learned.Remove(w.Key);
        if (changed) Save();
    }

    private void Save()
    {
        Version++;
        config.LearnedWords = string.Join('\n', learned.Order(StringComparer.Ordinal));
        config.Save();
    }
}
