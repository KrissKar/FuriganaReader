using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Windowing;
using FuriganaReader.Core;

namespace FuriganaReader.Windows;

/// <summary>
/// The Vocabulary window (in the Learn section): the JLPT vocabulary written in kana first, so words can be learned before
/// their kanji. Levels and a search on the left; on the right the words, each with its romaji,
/// its kanji spelling (can be hidden), its kind and its main meaning. Only the rows on screen are drawn.
/// Right-clicking a word marks it as learned; clicking a kanji in its spelling opens that kanji in
/// the Kanji List.
/// </summary>
public class WordsWindow : Window, IDisposable
{
    private static readonly Vector2 WindowSize = new(960f, 620f);
    private const float SideWidth = 250f;
    private const float RowHeight = 62f;

    private readonly Plugin plugin;
    private readonly IFontAtlas atlas;
    private IFontHandle? textFont;
    private IFontHandle? wordFont;

    private int level = 5;                      // 0: all levels
    private int sort;                           // 0 none (list order, numbers in counting order), 1 A–Z, 2 by level
    private static readonly string[] Sorts = ["None", "A–Z", "Level"];
    private string category = string.Empty;   // empty: all
    private int adjectives;                     // with Adjectives chosen: 0 all, 1 i-adjectives, 2 na-adjectives
    private static readonly string[] AdjectiveKinds = ["All", "I-adjectives", "Na-adjectives"];
    private string search = string.Empty;
    private bool showRomaji = true;
    private bool showKanji = true;
    private bool hideLearned;

    // Learned words per level (index 0: all levels) and the labels drawn for them ("40/711"),
    // counted again only when the learned words change.
    private readonly int[] learnedCounts = new int[6];
    private readonly string[] levelCountLabels = new string[6];
    private int countedVersion = -1;

    // The list shown, rebuilt only when what it depends on changes.
    private List<WordInfo> shown = new();
    private List<WordInfo> source = new();          // the level or search results, before the category
    private (int Level, string Category, int Adjectives, int Sort, string Search) shownFor = (-1, "?", 0, 0, string.Empty);
    private int shownLearnedVersion = -1;            // with learned words hidden: the learned words the list was built for
    private bool scrollToTop;
    private readonly List<(string Name, string Label)> chips = new();
    private List<WordInfo>? chipsFor;                 // the source the chips were counted for

    private static readonly Vector2 PanelPadding = new(14f, 12f);
    private static readonly int[] LevelOrder = [0, 5, 4, 3, 2, 1];
    private static readonly string[] LevelNames = ["All levels", "JLPT N1", "JLPT N2", "JLPT N3", "JLPT N4", "JLPT N5"];
    private static readonly (string Label, string Id)[] HeaderSwitches =
        [("Romaji", "##wordromaji"), ("Kanji", "##wordkanji"), ("Hide learned", "##wordhide")];   // right to left

    public WordsWindow(Plugin plugin)
        : base("Vocabulary###FuriganaWordsWindow")
    {
        Size = WindowSize;
        SizeCondition = ImGuiCond.Always;
        this.plugin = plugin;
        atlas = JapaneseFonts.NewAtlas("FuriganaWords");
    }

    public void Dispose() => atlas.Dispose();

    public override void OnOpen()
    {
        plugin.Words.EnsureLoading();
        plugin.Kanji.EnsureLoading();   // to open a word's kanji in the Kanji List
    }

    public override void PreDraw()
    {
        Flags = ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
        Theme.Push();
    }

    public override void PostDraw() => Theme.Pop();

    public override void Draw()
    {
        var words = plugin.Words;
        if (!words.Ready)
        {
            ImGui.TextColored(Theme.TextDim, words.Error != null ? $"Could not load the word list: {words.Error}" : "Loading the word list...");
            return;
        }
        textFont ??= JapaneseFonts.Noto(atlas, 16f, words.GlyphRanges);
        wordFont ??= JapaneseFonts.Noto(atlas, 24f, words.GlyphRanges);

        DrawHeader();

        var avail = ImGui.GetContentRegionAvail();
        Theme.PanelBegin("##wordside", new Vector2(SideWidth, avail.Y), scroll: true, scrollbar: false, padding: PanelPadding);
        DrawSide(words);
        Theme.PanelEnd();

        ImGui.SameLine(0f, 14f);
        Theme.PanelBegin("##wordlist", new Vector2(avail.X - SideWidth - 14f, avail.Y), padding: PanelPadding);
        DrawList(words);
        Theme.PanelEnd();
    }

    // Title on the left; the kanji and romaji switches on the right; a line about the window.
    private void DrawHeader()
    {
        var startX = ImGui.GetCursorPosX();
        var startY = ImGui.GetCursorPosY();
        var width = ImGui.GetContentRegionAvail().X;
        var rowHeight = ImGui.GetFrameHeight() + 10f;

        using (Theme.HeaderFont?.Push())
        {
            ImGui.SetCursorPosY(startY + (rowHeight - ImGui.GetTextLineHeight()) / 2f);
            ImGui.TextUnformatted("Vocabulary");
        }

        var switchWidth = ImGui.GetFrameHeight() * 1.8f;
        var x = startX + width;
        for (var i = 0; i < HeaderSwitches.Length; i++)
        {
            var (label, id) = HeaderSwitches[i];
            x -= switchWidth;
            ImGui.SetCursorPos(new Vector2(x, startY + (rowHeight - ImGui.GetFrameHeight()) / 2f));
            ref var value = ref i == 0 ? ref showRomaji : ref i == 1 ? ref showKanji : ref hideLearned;
            Theme.Switch(id, ref value);
            x -= 8f + ImGui.CalcTextSize(label).X;
            ImGui.SetCursorPos(new Vector2(x, startY + (rowHeight - ImGui.GetTextLineHeight()) / 2f));
            ImGui.TextColored(Theme.TextDim, label);
            x -= 24f;
        }

        ImGui.SetCursorPos(new Vector2(startX, startY + rowHeight + 4f));
        ImGui.TextColored(Theme.TextDim, "Words by JLPT level, in kana first. Right-click a word to mark it as learned; click a kanji to open it in the Kanji List.");
        ImGui.Dummy(new Vector2(0f, 4f));
    }

    // The search box, the levels, then the categories.
    private void DrawSide(WordList words)
    {
        var width = ImGui.GetContentRegionAvail().X;
        ImGui.SetNextItemWidth(width);
        using (textFont.PushIfReady())
        using (Dalamud.Interface.Utility.Raii.ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(10f, 7f)))
            ImGui.InputTextWithHint("##wordsearch", "Kana, romaji or English", ref search, 64);

        ImGui.Dummy(new Vector2(0f, 8f));
        var searching = search.Trim().Length > 0;
        CountLearned(words);
        foreach (var n in LevelOrder)
        {
            if (LevelRow(n, levelCountLabels[n], !searching && level == n, width))
            {
                level = n;
                search = string.Empty;
            }
            ImGui.Dummy(new Vector2(0f, 1f));
        }

        if (!searching && level > 0)
        {
            ImGui.Dummy(new Vector2(0f, 4f));
            DrawMarkLevel(words.Level(level), width);
        }

        Refresh(words);
        ImGui.Dummy(new Vector2(0f, 8f));
        ImGui.TextColored(Theme.TextDim, "TYPE");
        ImGui.Dummy(new Vector2(0f, 2f));
        DrawCategories(width);
    }

    // The category chips, wrapping: "All" then every category the current list has, with counts.
    private void DrawCategories(float width)
    {
        if (chipsFor != source) BuildChips();
        if (category.Length > 0 && !chips.Exists(c => c.Name == category)) category = string.Empty;

        var draw = ImGui.GetWindowDrawList();
        var origin = ImGui.GetCursorScreenPos();
        var x = 0f;
        var y = 0f;
        var height = ImGui.GetTextLineHeight() + 8f;
        for (var i = 0; i < chips.Count; i++)
        {
            var (name, label) = chips[i];
            var w = ImGui.CalcTextSize(label).X + 16f;
            if (x > 0f && x + w > width) { x = 0f; y += height + 5f; }
            var pos = origin + new Vector2(x, y);
            ImGui.SetCursorScreenPos(pos);
            ImGui.PushID(i);
            if (ImGui.InvisibleButton("##cat", new Vector2(w, height)))
            {
                category = name;
                adjectives = 0;
            }
            ImGui.PopID();
            var active = category == name;
            var hovered = ImGui.IsItemHovered();
            draw.AddRectFilled(pos, pos + new Vector2(w, height),
                ImGui.GetColorU32(active ? Theme.Accent : hovered ? Theme.FrameHover : Theme.Frame), height / 2f);
            draw.AddText(pos + new Vector2(8f, 4f), ImGui.GetColorU32(active ? Theme.AccentText : hovered ? Theme.Text : Theme.TextDim), label);
            x += w + 5f;
        }
        ImGui.SetCursorScreenPos(origin);
        ImGui.Dummy(new Vector2(width, y + height));
    }

    // The chips for the current level or search, with their counts: "All" first, then each category it has.
    private void BuildChips()
    {
        var counts = new Dictionary<string, int>();
        foreach (var w in source) counts[w.Category] = counts.GetValueOrDefault(w.Category) + 1;
        chips.Clear();
        chips.Add((string.Empty, $"All  {source.Count}"));
        foreach (var c in WordList.Categories)
            if (counts.TryGetValue(c, out var n)) chips.Add((c, $"{c}  {n}"));
        chipsFor = source;
    }

    // The learned count of each level, counted again when the learned words change.
    private void CountLearned(WordList words)
    {
        var known = Plugin.KnownWords;
        if (countedVersion == known.Version && levelCountLabels[0] != null) return;
        learnedCounts[0] = 0;
        for (var n = 1; n <= 5; n++)
        {
            var list = words.Level(n);
            var learned = 0;
            foreach (var w in list)
                if (known.IsLearned(w)) learned++;
            learnedCounts[n] = learned;
            learnedCounts[0] += learned;
            levelCountLabels[n] = $"{learned}/{list.Count}";
        }
        levelCountLabels[0] = $"{learnedCounts[0]}/{words.Count}";
        countedVersion = known.Version;
    }

    // Marks every word of the level as learned (or, when all are, as not learned). Needs Ctrl held,
    // so a stray click cannot change a whole level.
    private void DrawMarkLevel(IReadOnlyList<WordInfo> levelWords, float width)
    {
        var all = levelWords.Count > 0 && learnedCounts[level] == levelWords.Count;
        var ctrl = ImGui.GetIO().KeyCtrl;
        ImGui.BeginDisabled(!ctrl);
        if (Theme.AccentButton(all ? $"Unmark all of N{level}" : $"Mark all of N{level} as learned", width))
            Plugin.KnownWords.SetMany(levelWords, !all);
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip($"Hold Ctrl and click to change every word in N{level}");
    }

    // Rebuilds the list when the level, search or category changed.
    private void Refresh(WordList words)
    {
        var query = search.Trim();
        var learnedVersion = hideLearned ? Plugin.KnownWords.Version : -1;
        var same = shownFor == (level, category, adjectives, sort, query);
        if (same && shownLearnedVersion == learnedVersion) return;
        if (shownFor.Level != level || shownFor.Search != query)
            source = query.Length > 0 ? words.Search(query) : level == 0 ? words.All.ToList() : words.Level(level).ToList();
        IEnumerable<WordInfo> list = category.Length == 0 ? source : source.Where(w => w.Category == category);
        if (category == "Adjectives" && adjectives > 0)
            list = list.Where(w => w.IsIAdjective == (adjectives == 1));
        if (hideLearned)
            list = list.Where(w => !Plugin.KnownWords.IsLearned(w));

        list = sort switch
        {
            1 => list.OrderBy(w => w.SortKana, StringComparer.Ordinal),
            2 => list.OrderByDescending(w => w.Level).ThenBy(w => w.SortKana, StringComparer.Ordinal),
            // None keeps the list's own order, but numbers go in counting order: いち, に, さん…
            // then ひとつ, ふたつ… (a stable sort, so everything else stays where it was).
            _ => category == "Numbers"
                ? list.OrderBy(w => w.NumberValue == null).ThenBy(w => w.NativeNumber)
                      .ThenBy(w => w.NumberValue ?? 0).ThenByDescending(w => w.Level)
                : list,
        };
        shown = list.ToList();
        shownFor = (level, category, adjectives, sort, query);
        shownLearnedVersion = learnedVersion;
        if (!same) scrollToTop = true;   // marking a word keeps the place in the list
    }

    // A level: its name, and on the right how many of its words are learned ("40/711").
    private static bool LevelRow(int n, string countText, bool active, float width)
    {
        var pos = ImGui.GetCursorScreenPos();
        var size = new Vector2(width, 32f);
        ImGui.PushID(n);
        var clicked = ImGui.InvisibleButton("##wordlevel", size);
        ImGui.PopID();
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();

        if (active)
        {
            draw.AddRectFilled(pos, pos + size, ImGui.GetColorU32(Theme.AccentDark), 8f);
            draw.AddRectFilled(pos + new Vector2(0f, 9f), pos + new Vector2(4f, size.Y - 9f), ImGui.GetColorU32(Theme.Accent), 2f);
        }
        else if (hovered)
        {
            draw.AddRectFilled(pos, pos + size, ImGui.GetColorU32(Theme.FrameHover), 8f);
        }

        var name = LevelNames[n];
        var nameSize = ImGui.CalcTextSize(name);
        draw.AddText(pos + new Vector2(16f, (size.Y - nameSize.Y) / 2f), ImGui.GetColorU32(active || hovered ? Theme.Text : Theme.TextDim), name);
        var countSize = ImGui.CalcTextSize(countText);
        draw.AddText(pos + new Vector2(size.X - countSize.X - 12f, (size.Y - countSize.Y) / 2f),
            ImGui.GetColorU32(active ? Theme.Accent : Theme.TextDim), countText);
        return clicked;
    }

    private void DrawList(WordList words)
    {
        // Title (level or search, and the category), the count beside it.
        Refresh(words);
        var query = search.Trim();
        var title = (query.Length > 0 ? "Search" : level == 0 ? "All levels" : $"JLPT N{level}") + (category.Length > 0 ? $"  ·  {category}" : string.Empty);
        var startX = ImGui.GetCursorPosX();
        var startY = ImGui.GetCursorPosY();
        var width = ImGui.GetContentRegionAvail().X;
        using (Theme.TitleFont?.Push()) ImGui.TextUnformatted(title);
        ImGui.SameLine(0f, 14f);
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + 3f);
        ImGui.TextColored(Theme.Accent, shown.Count == 1 ? "1 word" : $"{shown.Count} words");

        // The sort on the right.
        var sortWidth = Theme.SegmentedWidth(Sorts);
        ImGui.SetCursorPos(new Vector2(startX + width - sortWidth, startY));
        Theme.Segmented("##wordsort", Sorts, ref sort);
        var sortLabel = ImGui.CalcTextSize("Sort");
        ImGui.SetCursorPos(new Vector2(startX + width - sortWidth - sortLabel.X - 10f, startY + (ImGui.GetFrameHeight() - sortLabel.Y) / 2f));
        ImGui.TextColored(Theme.TextDim, "Sort");
        ImGui.SetCursorPos(new Vector2(startX, startY + ImGui.GetFrameHeight() + 6f));

        // Adjectives: all, or only the i- or na-adjectives.
        if (category == "Adjectives")
        {
            Theme.Segmented("##adjectives", AdjectiveKinds, ref adjectives);
            ImGui.Dummy(new Vector2(0f, 2f));
        }
        ImGui.Dummy(new Vector2(0f, 2f));

        // The rows. Only the ones on screen are drawn; the space of the others is kept with Dummy.
        ImGui.BeginChild("##wordrows", Vector2.Zero, false, ImGuiWindowFlags.AlwaysVerticalScrollbar);
        if (scrollToTop)
        {
            ImGui.SetScrollY(0f);
            scrollToTop = false;
        }

        if (shown.Count == 0)
        {
            ImGui.TextColored(Theme.TextDim, "No words found.");
        }
        else
        {
            var rowWidth = ImGui.GetContentRegionAvail().X;
            var first = Math.Clamp((int)(ImGui.GetScrollY() / RowHeight), 0, shown.Count - 1);
            var visible = (int)(ImGui.GetWindowHeight() / RowHeight) + 2;
            var last = Math.Min(shown.Count, first + visible);

            if (first > 0) ImGui.Dummy(new Vector2(rowWidth, first * RowHeight));
            for (var i = first; i < last; i++)
                DrawRow(shown[i], i, rowWidth);
            if (last < shown.Count) ImGui.Dummy(new Vector2(rowWidth, (shown.Count - last) * RowHeight));
        }
        ImGui.EndChild();
    }

    // A word: its kana large with the romaji under it, the kanji spelling beside it; on the right
    // its kind and its meaning. A learned word has a gold tint and gold kana.
    private void DrawRow(WordInfo w, int index, float width)
    {
        var draw = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        ImGui.PushID(index);
        ImGui.InvisibleButton("##word", new Vector2(width, RowHeight));
        ImGui.PopID();
        var hovered = ImGui.IsItemHovered();
        var learned = Plugin.KnownWords.IsLearned(w);
        if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
        {
            learned = !learned;
            Plugin.KnownWords.Set(w, learned);
        }

        if (learned)
        {
            draw.AddRectFilled(pos, pos + new Vector2(width, RowHeight - 2f), ImGui.GetColorU32(Theme.AccentDark with { W = hovered ? 0.55f : 0.35f }), 6f);
            draw.AddRectFilled(pos + new Vector2(0f, 12f), pos + new Vector2(3f, RowHeight - 14f), ImGui.GetColorU32(Theme.Accent), 2f);
        }
        else if (hovered)
        {
            draw.AddRectFilled(pos, pos + new Vector2(width, RowHeight - 2f), ImGui.GetColorU32(Theme.FrameHover), 6f);
        }

        // Left: kana, romaji under it, kanji beside it.
        var leftWidth = Math.Min(330f, width * 0.42f);
        Vector2 kanaSize;
        using (wordFont.PushIfReady())
        {
            kanaSize = ImGui.CalcTextSize(w.Kana);
            var kanaY = showRomaji ? pos.Y + 4f : pos.Y + (RowHeight - kanaSize.Y) / 2f;
            draw.AddText(new Vector2(pos.X + 12f, kanaY), ImGui.GetColorU32(learned ? Theme.AccentHover : Theme.Text), w.Kana);
        }
        if (showRomaji)
            draw.AddText(new Vector2(pos.X + 12f, pos.Y + RowHeight - ImGui.GetTextLineHeight() - 8f), ImGui.GetColorU32(Theme.TextDim), w.Romaji);
        if (showKanji && w.Kanji.Length > 0)
        {
            using (textFont.PushIfReady())
            {
                var kanaY = showRomaji ? pos.Y + 4f : pos.Y + (RowHeight - kanaSize.Y) / 2f;
                var lineHeight = ImGui.GetTextLineHeight();
                var start = new Vector2(pos.X + 12f + kanaSize.X + 12f, kanaY + kanaSize.Y - lineHeight - 3f);
                DrawKanji(draw, w, start, pos.X + leftWidth - 24f, hovered);
            }
        }

        // Right: the kind (and level, in search results), then the meanings.
        var x = pos.X + leftWidth;
        var top = pos.Y + 8f;
        // The level, then the kind of word.
        x = Pill(draw, $"N{w.Level}", x, top, Theme.Frame, Theme.Text);
        if (w.PartOfSpeech.Length > 0)
            x = Pill(draw, w.PartOfSpeech, x, top, Theme.AccentDark, Theme.AccentHover);
        x += 6f;
        // One meaning: the main one, as a learner would be taught it (brackets give context where
        // the word needs it, like "(doing) together").
        var right = pos.X + width - 12f;
        var meaning = w.Meaning;
        if (meaning.Length > 0)
        {
            var size = ImGui.CalcTextSize(meaning);
            var fits = x + size.X <= right;
            var y = fits ? top + 2f : top + ImGui.GetTextLineHeight() + 12f;
            draw.AddText(new Vector2(fits ? x : pos.X + leftWidth, y), ImGui.GetColorU32(Theme.Text),
                Fit(meaning, right - (fits ? x : pos.X + leftWidth)));
        }

        draw.AddLine(new Vector2(pos.X + 8f, pos.Y + RowHeight - 1f), new Vector2(pos.X + width - 8f, pos.Y + RowHeight - 1f),
            ImGui.GetColorU32(Theme.CardBorder with { W = 0.5f }));
    }

    // The kanji spelling, one character at a time: a kanji of the Kanji List lights up gold under
    // the mouse and opens there when clicked.
    private void DrawKanji(ImDrawListPtr draw, WordInfo w, Vector2 start, float right, bool rowHovered)
    {
        var kanji = plugin.Kanji;
        var mouse = ImGui.GetMousePos();
        var lineHeight = ImGui.GetTextLineHeight();
        var x = start.X;
        for (var i = 0; i < w.KanjiChars.Length; i++)
        {
            var ch = w.Kanji[i];
            var text = w.KanjiChars[i];
            var size = ImGui.CalcTextSize(text);
            if (x + size.X > right)
            {
                draw.AddText(new Vector2(x, start.Y), ImGui.GetColorU32(Theme.TextDim), "…");
                return;
            }

            var info = kanji.Ready ? kanji.Find(ch) : null;
            var color = Theme.TextDim;
            if (info != null)
            {
                color = Theme.Text;
                var over = rowHovered && mouse.X >= x && mouse.X < x + size.X && mouse.Y >= start.Y && mouse.Y < start.Y + lineHeight;
                if (over)
                {
                    color = Theme.Accent;
                    ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                    draw.AddLine(new Vector2(x, start.Y + lineHeight), new Vector2(x + size.X, start.Y + lineHeight), ImGui.GetColorU32(Theme.Accent), 1f);
                    ImGui.SetTooltip(info.Meanings.Length > 0 ? $"{ch}  {info.Meanings[0]}  (open in the Kanji List)" : "Open in the Kanji List");
                    if (ImGui.IsMouseClicked(ImGuiMouseButton.Left)) plugin.ShowKanji(ch);
                }
            }
            draw.AddText(new Vector2(x, start.Y), ImGui.GetColorU32(color), text);
            x += size.X;
        }

        if (w.UsuallyKana)
        {
            const string note = "  (rarely in kanji)";
            var size = ImGui.CalcTextSize(note);
            if (x + size.X <= right) draw.AddText(new Vector2(x, start.Y), ImGui.GetColorU32(Theme.TextDim), note);
        }
    }

    // A small rounded tag; returns where the next one goes.
    private static float Pill(ImDrawListPtr draw, string text, float x, float top, Vector4 fill, Vector4 color)
    {
        var size = ImGui.CalcTextSize(text);
        draw.AddRectFilled(new Vector2(x, top), new Vector2(x + size.X + 14f, top + size.Y + 4f), ImGui.GetColorU32(fill), (size.Y + 4f) / 2f);
        draw.AddText(new Vector2(x + 7f, top + 2f), ImGui.GetColorU32(color), text);
        return x + size.X + 14f + 6f;
    }

    // Text cut to a width with "…" (measured in the current font).
    private static string Fit(string text, float width)
    {
        if (width <= 0f) return string.Empty;
        if (ImGui.CalcTextSize(text).X <= width) return text;
        var lo = 0;
        var hi = text.Length;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if (ImGui.CalcTextSize(text[..mid] + "…").X <= width) lo = mid;
            else hi = mid - 1;
        }
        return text[..lo].TrimEnd() + "…";
    }
}
