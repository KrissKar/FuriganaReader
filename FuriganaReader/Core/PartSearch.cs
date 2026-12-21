using System.Collections.Generic;
using System.Linq;

namespace FuriganaReader.Core;

/// <summary>
/// Finding kanji by their parts: the parts chosen in the parts window, and the JLPT kanji that
/// have all of them. Both Kanji List styles show these kanji while any part is chosen.
/// </summary>
public sealed class PartSearch
{
    private readonly KanjiData data;
    private readonly HashSet<KanjiPart> chosen = new();
    private List<KanjiInfo> matches = new();
    private readonly HashSet<KanjiPart> possible = new();

    public PartSearch(KanjiData data) => this.data = data;

    /// <summary>Goes up every time the chosen parts change, so the lists know to refresh.</summary>
    public int Version { get; private set; }

    public bool Active => chosen.Count > 0;

    public IReadOnlyCollection<KanjiPart> Chosen => chosen;

    /// <summary>The JLPT kanji with every chosen part, N5 first.</summary>
    public IReadOnlyList<KanjiInfo> Matches => matches;

    public bool IsChosen(KanjiPart part) => chosen.Contains(part);

    /// <summary>Whether choosing this part as well would still leave some kanji.</summary>
    public bool IsPossible(KanjiPart part) => !Active || possible.Contains(part);

    public void Toggle(KanjiPart part)
    {
        if (!chosen.Remove(part)) chosen.Add(part);
        Update();
    }

    public void Clear()
    {
        if (chosen.Count == 0) return;
        chosen.Clear();
        Update();
    }

    /// <summary>Of these kanji, the ones with every chosen part (all of them while none is chosen).</summary>
    public IReadOnlyList<KanjiInfo> Filter(IReadOnlyList<KanjiInfo> kanji) =>
        Active ? kanji.Where(Has).ToList() : kanji;

    private bool Has(KanjiInfo info)
    {
        var parts = data.PartsOf(info.Kanji);
        foreach (var part in chosen)
            if (System.Array.IndexOf(parts, part) < 0) return false;
        return true;
    }

    private void Update()
    {
        Version++;
        matches = Active ? data.All.Where(Has).ToList() : new List<KanjiInfo>();
        possible.Clear();
        foreach (var k in matches)
            foreach (var p in data.PartsOf(k.Kanji))
                possible.Add(p);
    }
}
