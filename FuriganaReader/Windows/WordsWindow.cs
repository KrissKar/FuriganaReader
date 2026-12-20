using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Windowing;
using FuriganaReader.Core;

namespace FuriganaReader.Windows;

/// <summary>
/// The Vocabulary window (in the Learn section): the JLPT vocabulary written in kana first, so words can be learned before
/// their kanji. Levels and a search on the left; on the right the words, each with its romaji,
/// its kanji spelling (can be hidden), its kind and its main meaning. Only the rows on screen are drawn.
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

    // The list shown, rebuilt only when what it depends on changes.
    private List<WordInfo> shown = new();
    private List<WordInfo> source = new();          // the level or search results, before the category
    private (int Level, string Category, int Adjectives, int Sort, string Search) shownFor = (-1, "?", 0, 0, string.Empty);
    private bool scrollToTop;

    public WordsWindow(Plugin plugin)
        : base("Vocabulary###FuriganaWordsWindow")
    {
        Size = WindowSize;
        SizeCondition = ImGuiCond.Always;
        this.plugin = plugin;
        atlas = Plugin.PluginInterface.UiBuilder.CreateFontAtlas(FontAtlasAutoRebuildMode.Async, true, "FuriganaWords");
    }

    public void Dispose() => atlas.Dispose();

    public override void OnOpen() => plugin.Words.EnsureLoading();

    public override void PreDraw()
    {
        Flags = ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
        Theme.Push();
    }

    public override void PostDraw() => Theme.Pop();

    private IFontHandle Noto(float sizePx, ushort[] ranges) =>
        atlas.NewDelegateFontHandle(e =>
            e.OnPreBuild(tk => tk.AddDalamudAssetFont(
                DalamudAsset.NotoSansCjkMedium,
                new SafeFontConfig { SizePx = sizePx, GlyphRanges = ranges })));

    public override void Draw()
    {
        var words = plugin.Words;
        if (!words.Ready)
        {
            ImGui.TextColored(Theme.TextDim, words.Error != null ? $"Could not load the word list: {words.Error}" : "Loading the word list...");
            return;
        }
        textFont ??= Noto(16f, words.GlyphRanges);
        wordFont ??= Noto(24f, words.GlyphRanges);

        DrawHeader();

        var avail = ImGui.GetContentRegionAvail();
        PanelBegin("##wordside", new Vector2(SideWidth, avail.Y), scrollable: true);
        DrawSide(words);
        PanelEnd();

        ImGui.SameLine(0f, 14f);
        PanelBegin("##wordlist", new Vector2(avail.X - SideWidth - 14f, avail.Y));
        DrawList(words);
        PanelEnd();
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
        foreach (var (label, id) in new[] { ("Romaji", "##wordromaji"), ("Kanji", "##wordkanji") })
        {
            x -= switchWidth;
            ImGui.SetCursorPos(new Vector2(x, startY + (rowHeight - ImGui.GetFrameHeight()) / 2f));
            if (id == "##wordromaji") Theme.Switch(id, ref showRomaji);
            else Theme.Switch(id, ref showKanji);
            x -= 8f + ImGui.CalcTextSize(label).X;
            ImGui.SetCursorPos(new Vector2(x, startY + (rowHeight - ImGui.GetTextLineHeight()) / 2f));
            ImGui.TextColored(Theme.TextDim, label);
            x -= 24f;
        }

        ImGui.SetCursorPos(new Vector2(startX, startY + rowHeight + 4f));
        ImGui.TextColored(Theme.TextDim, "Japanese words by JLPT level, written in kana first, so you can learn them before their kanji.");
        ImGui.Dummy(new Vector2(0f, 4f));
    }

    // The search box, the levels, then the categories.
    private void DrawSide(WordList words)
    {
        var width = ImGui.GetContentRegionAvail().X;
        ImGui.SetNextItemWidth(width);
        using (textFont!.Available ? textFont.Push() : null)
        using (Dalamud.Interface.Utility.Raii.ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(10f, 7f)))
            ImGui.InputTextWithHint("##wordsearch", "Kana, romaji or English", ref search, 64);

        ImGui.Dummy(new Vector2(0f, 8f));
        var searching = search.Trim().Length > 0;
        foreach (var n in new[] { 0, 5, 4, 3, 2, 1 })
        {
            if (LevelRow(n, n == 0 ? words.Count : words.Level(n).Count, !searching && level == n, width))
            {
                level = n;
                search = string.Empty;
            }
            ImGui.Dummy(new Vector2(0f, 1f));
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
        var counts = source.GroupBy(w => w.Category).ToDictionary(g => g.Key, g => g.Count());
        var chips = new List<(string Name, string Label)> { (string.Empty, $"All  {source.Count}") };
        foreach (var c in WordList.Categories)
            if (counts.TryGetValue(c, out var n)) chips.Add((c, $"{c}  {n}"));
        if (category.Length > 0 && !counts.ContainsKey(category)) category = string.Empty;

        var draw = ImGui.GetWindowDrawList();
        var origin = ImGui.GetCursorScreenPos();
        var x = 0f;
        var y = 0f;
        var height = ImGui.GetTextLineHeight() + 8f;
        foreach (var (name, label) in chips)
        {
            var w = ImGui.CalcTextSize(label).X + 16f;
            if (x > 0f && x + w > width) { x = 0f; y += height + 5f; }
            var pos = origin + new Vector2(x, y);
            ImGui.SetCursorScreenPos(pos);
            if (ImGui.InvisibleButton("##cat" + label, new Vector2(w, height)))
            {
                category = name;
                adjectives = 0;
            }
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

    // Rebuilds the list when the level, search or category changed.
    private void Refresh(WordList words)
    {
        var query = search.Trim();
        if (shownFor == (level, category, adjectives, sort, query)) return;
        if (shownFor.Level != level || shownFor.Search != query)
            source = query.Length > 0 ? words.Search(query) : level == 0 ? words.All.ToList() : words.Level(level).ToList();
        IEnumerable<WordInfo> list = category.Length == 0 ? source : source.Where(w => w.Category == category);
        if (category == "Adjectives" && adjectives > 0)
            list = list.Where(w => w.IsIAdjective == (adjectives == 1));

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
        scrollToTop = true;
    }

    private static bool LevelRow(int n, int count, bool active, float width)
    {
        var pos = ImGui.GetCursorScreenPos();
        var size = new Vector2(width, 32f);
        var clicked = ImGui.InvisibleButton("##wordlevel" + n, size);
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

        var name = n == 0 ? "All levels" : $"JLPT N{n}";
        var nameSize = ImGui.CalcTextSize(name);
        draw.AddText(pos + new Vector2(16f, (size.Y - nameSize.Y) / 2f), ImGui.GetColorU32(active || hovered ? Theme.Text : Theme.TextDim), name);
        var countText = count.ToString();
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
        var sortWidth = Sorts.Sum(k => ImGui.CalcTextSize(k).X + 24f) + 4f;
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
    // its kind and its meaning.
    private void DrawRow(WordInfo w, int index, float width)
    {
        var draw = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton("##word" + index, new Vector2(width, RowHeight));
        var hovered = ImGui.IsItemHovered();
        if (hovered) draw.AddRectFilled(pos, pos + new Vector2(width, RowHeight - 2f), ImGui.GetColorU32(Theme.FrameHover), 6f);

        // Left: kana, romaji under it, kanji beside it.
        var leftWidth = Math.Min(330f, width * 0.42f);
        Vector2 kanaSize;
        using (wordFont!.Available ? wordFont.Push() : null)
        {
            kanaSize = ImGui.CalcTextSize(w.Kana);
            var kanaY = showRomaji ? pos.Y + 4f : pos.Y + (RowHeight - kanaSize.Y) / 2f;
            draw.AddText(new Vector2(pos.X + 12f, kanaY), ImGui.GetColorU32(Theme.Text), w.Kana);
        }
        if (showRomaji)
            draw.AddText(new Vector2(pos.X + 12f, pos.Y + RowHeight - ImGui.GetTextLineHeight() - 8f), ImGui.GetColorU32(Theme.TextDim), w.Romaji);
        if (showKanji && w.Kanji.Length > 0)
        {
            using (textFont!.Available ? textFont.Push() : null)
            {
                var kanji = w.UsuallyKana ? $"{w.Kanji}  (rarely in kanji)" : w.Kanji;
                var kanaY = showRomaji ? pos.Y + 4f : pos.Y + (RowHeight - kanaSize.Y) / 2f;
                var size = ImGui.CalcTextSize(kanji);
                draw.AddText(new Vector2(pos.X + 12f + kanaSize.X + 12f, kanaY + kanaSize.Y - size.Y - 3f),
                    ImGui.GetColorU32(Theme.TextDim), Fit(kanji, leftWidth - kanaSize.X - 36f));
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

    // A card panel. A scrollable one scrolls with the wheel (no bar) if its content runs long.
    private static void PanelBegin(string id, Vector2 size, bool scrollable = false)
    {
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Theme.CardBg);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(14f, 12f));
        ImGui.BeginChild(id, size, false, ImGuiWindowFlags.AlwaysUseWindowPadding | ImGuiWindowFlags.NoScrollbar |
            (scrollable ? ImGuiWindowFlags.None : ImGuiWindowFlags.NoScrollWithMouse));
    }

    private static void PanelEnd()
    {
        ImGui.EndChild();
        ImGui.PopStyleVar();
        ImGui.PopStyleColor();
    }
}
