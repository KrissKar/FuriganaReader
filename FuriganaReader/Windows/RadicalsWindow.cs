using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using FuriganaReader.Core;
using static FuriganaReader.Windows.ScaledText;

namespace FuriganaReader.Windows;

/// <summary>
/// The Radicals window (in the Learn section), laid out like the Kanji List: a search at the top,
/// an Important button and small stroke-count buttons on the left, and the 321 radicals of Kanji alive as tiles (the 214
/// classical radicals and their variants). Clicking one opens a panel: the radical, its reading and
/// meaning, its variants and where each sits in a kanji, the kind of words it creates, what it first
/// depicted, and a few kanji that use it. Sizes and colours are the Kanji List's.
/// </summary>
public class RadicalsWindow : Window, IDisposable
{
    // Layout in unscaled units, the same as the Kanji List.
    private const float LeftWidth = 660f;
    private const float RightWidth = 540f;
    private const float BaseHeight = 640f;
    private const int Columns = 10;
    private const int StrokeColumns = 3;
    private const float StrokeButton = 44f;     // the square stroke buttons
    private const float StrokeGap = 6f;
    private const float StrokesWidth = StrokeButton * StrokeColumns + StrokeGap * (StrokeColumns - 1) + 6f;

    private const float TitlePx = 32f;
    private const float HeadingPx = 26f;
    private const float ContentPx = 22f;
    private const float CounterPx = 20f;
    private const float BodyPx = 18f;
    private const float StrokeButtonPx = 17f;
    private const float BigPx = 140f;
    private const float RowTilePx = 60f;
    private const float IconPx = 22f;

    private const float UiFontPx = 40f;
    private const float BigFontPx = 200f;
    private const int BigFontCacheSize = 16;

    private static readonly Vector4 Gray = Theme.TextDim;

    // Where a radical sits, as shown: in English, and its Japanese name.
    private static readonly Dictionary<string, (string Where, string Japanese)> Positions = new()
    {
        [""] = ("Full form", string.Empty),
        ["hen"] = ("On the left", "へん"),
        ["tsukuri"] = ("On the right", "つくり"),
        ["kanmuri"] = ("On top", "かんむり"),
        ["ashi"] = ("At the bottom", "あし"),
        ["tare"] = ("Over the top and left", "たれ"),
        ["nyou"] = ("Under and to the left", "にょう"),
        ["kamae"] = ("Around the outside", "かまえ"),
        ["kunigamae"] = ("All the way around", "かまえ"),
        ["mongamae"] = ("Around the top and sides", "かまえ"),
        ["keigamae"] = ("Around the top and sides", "かまえ"),
        ["hakogamae"] = ("Around the top, left and bottom", "かまえ"),
        ["tsutsumigamae"] = ("Over the top and right", "かまえ"),
        ["kigamae"] = ("Over the top and right", "かまえ"),
        ["gyougamae"] = ("On both sides", "かまえ"),
    };

    private readonly Plugin plugin;
    private readonly RadicalList data = new();
    private readonly IFontAtlas uiAtlas;
    private IFontHandle? uiFont;

    // The big radical gets a font for that one character (as in the Kanji List), most recent last.
    private readonly Dictionary<string, IFontHandle> bigFonts = new();
    private readonly Dictionary<string, IFontAtlas> bigAtlases = new();
    private readonly List<string> bigFontOrder = new();

    // Worked out once the radicals are loaded.
    private bool prepared;
    private int[] strokeCounts = [];
    private string[] strokeLabels = [];
    private string[] strokeTooltips = [];

    private int strokes;                           // 0: all radicals
    private bool importantOnly;                    // only the radicals Kanji alive marks important
    private string importantTooltip = string.Empty;
    private string search = string.Empty;
    private Radical? selected;
    private Radical? nextSelected;
    private bool selectionChanged;
    private Radical[] shown = [];
    private (string Query, int Strokes, bool Important) shownFor = ("?", -1, false);
    private string titleText = string.Empty;
    private string countText = string.Empty;
    private float unit = 1f;

    // The open radical's text, worked out when it is opened.
    private string detailStrokes = string.Empty;
    private string detailPlace = string.Empty;
    private (Radical Radical, string Name, string Where)[] detailVariants = [];

    public RadicalsWindow(Plugin plugin)
        : base("Radicals###FuriganaRadicalsWindow",
               ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoResize)
    {
        this.plugin = plugin;
        Size = new Vector2(LeftWidth, BaseHeight);
        SizeCondition = ImGuiCond.Always;
        uiAtlas = JapaneseFonts.NewAtlas("FuriganaRadicals");
    }

    public void Dispose()
    {
        uiFont?.Dispose();
        foreach (var handle in bigFonts.Values) handle.Dispose();
        foreach (var atlas in bigAtlases.Values) atlas.Dispose();
        uiAtlas.Dispose();
    }

    public override void OnOpen()
    {
        data.EnsureLoading();
        plugin.Kanji.EnsureLoading(); // the examples open in the Kanji List
    }

    // Opening or closing the panel changes the width, before the window begins (as in the Kanji List).
    public override void PreDraw()
    {
        if (selectionChanged)
        {
            selected = nextSelected;
            selectionChanged = false;
            if (selected != null) Describe(selected);
        }

        Size = new Vector2(selected != null ? LeftWidth + RightWidth : LeftWidth, BaseHeight);
        Theme.Push();
    }

    public override void PostDraw() => Theme.Pop();

    public override void Draw()
    {
        try
        {
            DrawWindow();
        }
        finally
        {
            ImGui.SetWindowFontScale(1f);
        }
    }

    private void DrawWindow()
    {
        unit = ImGuiHelpers.GlobalScale;
        if (!data.Ready)
        {
            ImGui.TextColored(Gray, data.Error != null ? $"Could not load the radicals: {data.Error}" : "Loading the radicals...");
            return;
        }

        if (!prepared) Prepare();
        if (selected != null) RequestBigFont(selected.Text);

        using var font = uiFont.PushIfReady();

        // Search.
        TextSize(HeadingPx);
        ImGui.TextUnformatted("Search");
        TextSize(ContentPx);
        ImGui.SetNextItemWidth(440f * unit);
        using (ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(10f, 7f) * unit))
            ImGui.InputTextWithHint("##radicalsearch", "Enter a radical, its reading or its meaning to find it", ref search, 64);

        // Next to the search: the study guideline (what radicals are and how kanji use them).
        ImGui.SameLine(0f, 10f * unit);
        using (ImRaii.PushStyle(ImGuiStyleVar.FrameRounding, 6f * unit))
        {
            if (ImGui.Button("Study Guideline", new Vector2(180f * unit, ImGui.GetFrameHeight())))
                plugin.ToggleStudyGuide(StudySubject.Radicals);
        }
        if (ImGui.IsItemHovered()) Tooltip("What radicals are, how kanji use them, and where to start");
        TextSize(BodyPx);
        ImGui.Separator();

        var avail = ImGui.GetContentRegionAvail();
        var leftWidth = selected != null
            ? Math.Min(avail.X, LeftWidth * unit - 2f * ImGui.GetStyle().WindowPadding.X)
            : avail.X;

        using (var left = ImRaii.Child("RadicalsLeft", new Vector2(leftWidth, 0f), false))
        {
            if (left.Success)
            {
                TextSize(BodyPx);
                DrawStrokes();
                ImGui.SameLine();
                DrawGrid();
            }
        }

        if (selected != null)
        {
            ImGui.SameLine();
            using var card = ImRaii.PushColor(ImGuiCol.ChildBg, Theme.CardBg);
            using var pad = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(16f, 14f) * unit);
            using var right = ImRaii.Child("RadicalsRight", Vector2.Zero, false,
                ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.AlwaysUseWindowPadding);
            if (right.Success)
            {
                TextSize(BodyPx);
                DrawDetail(selected);
            }
        }
    }

    // The stroke counts there are, and the font: Noto for text, the radicals font for the radicals.
    private void Prepare()
    {
        prepared = true;
        strokeCounts = data.All.Select(r => r.Strokes).Distinct().Order().ToArray();
        strokeLabels = strokeCounts.Select(n => n.ToString()).ToArray();
        importantTooltip = $"The {data.All.Count(r => r.Important)} radicals worth learning first: they are in many common kanji";
        strokeTooltips = strokeCounts
            .Select(n => $"{data.All.Count(r => r.Strokes == n)} radicals with {n} stroke{(n == 1 ? "" : "s")}")
            .ToArray();

        ushort[] textBlocks = [.. JapaneseFonts.LatinAndPunctuation, 0x3041, 0x30FF];
        // 国 places the big radical by its ink, as in the Kanji List.
        var japanese = Positions.Values.SelectMany(p => p.Japanese).Concat(data.TextCharacters).Append('国');
        uiFont = JapaneseFonts.NotoWithRadicals(uiAtlas, UiFontPx,
            JapaneseFonts.Ranges(textBlocks, japanese),
            JapaneseFonts.Ranges([], data.RadicalCharacters));
    }

    // The open radical's header and variant lines.
    private void Describe(Radical r)
    {
        var same = data.All.Where(x => x.Strokes == r.Strokes).ToList();
        detailStrokes = r.Strokes == 1 ? "1 stroke" : $"{r.Strokes} strokes";
        detailPlace = $"{same.IndexOf(r) + 1}/{same.Count}";
        detailVariants = r.Family.Select(v =>
        {
            var (where, japanese) = Positions.TryGetValue(v.Position, out var p) ? p : (v.Position, string.Empty);
            return (v, v.Reading, japanese.Length > 0 ? $"{where}  ·  {japanese}" : where);
        }).ToArray();
    }

    // Sets the size of the text drawn next, in unscaled pixels (as in the Kanji List).
    private void TextSize(float px)
    {
        ImGui.SetWindowFontScale(1f);
        var current = ImGui.GetFontSize();
        ImGui.SetWindowFontScale(px * unit / Math.Max(0.01f, current));
    }

    private void RequestBigFont(string text)
    {
        if (bigFonts.ContainsKey(text))
        {
            bigFontOrder.Remove(text);
            bigFontOrder.Add(text);
            return;
        }

        var ch = text[0];
        var atlas = JapaneseFonts.NewAtlas($"FuriganaRadical{(int)ch:X}");
        bigAtlases[text] = atlas;
        bigFonts[text] = JapaneseFonts.Radicals(atlas, BigFontPx, [ch, ch, 0]);
        bigFontOrder.Add(text);

        while (bigFontOrder.Count > BigFontCacheSize)
        {
            var oldest = bigFontOrder[0];
            if (oldest == selected?.Text) break;
            bigFontOrder.RemoveAt(0);
            bigFonts[oldest].Dispose();
            bigAtlases[oldest].Dispose();
            bigFonts.Remove(oldest);
            bigAtlases.Remove(oldest);
        }
    }

    // On the left: the Important button, then the stroke counts as small buttons, three to a row.
    // Clicking one shows only those radicals; clicking it again shows all of them.
    private void DrawStrokes()
    {
        using var child = ImRaii.Child("RadicalStrokes", new Vector2(StrokesWidth * unit, 0f), false);
        if (!child.Success) return;

        var searching = search.Trim().Length > 0;
        var gap = StrokeGap * unit;
        var size = new Vector2(StrokeButton) * unit;

        ImGui.Dummy(new Vector2(1f, 16f * unit));
        var importantSize = new Vector2(size.X * StrokeColumns + gap * (StrokeColumns - 1), 32f * unit);
        if (FilterButton("##important", "! Important", importantSize, !searching && importantOnly, importantTooltip))
        {
            importantOnly = !(importantOnly && !searching);
            strokes = 0;
            search = string.Empty;
        }

        ImGui.Dummy(new Vector2(1f, 10f * unit));
        TextSize(CounterPx);
        ImGui.TextColored(Gray, "Strokes");
        ImGui.Dummy(new Vector2(1f, 4f * unit));

        // Placed by hand, so rows sit one gap apart, like the columns.
        var origin = ImGui.GetCursorPos();
        for (var i = 0; i < strokeCounts.Length; i++)
        {
            ImGui.SetCursorPos(origin + new Vector2(i % StrokeColumns * (size.X + gap), i / StrokeColumns * (size.Y + gap)));

            var n = strokeCounts[i];
            var active = !searching && !importantOnly && strokes == n;
            ImGui.PushID(n);
            if (FilterButton("##strokes", strokeLabels[i], size, active, strokeTooltips[i]))
            {
                strokes = active ? 0 : n;
                importantOnly = false;
                search = string.Empty;
            }
            ImGui.PopID();
        }
    }

    // A small filter button on the left: gold while chosen.
    private bool FilterButton(string id, string label, Vector2 size, bool active, string tooltip)
    {
        var draw = ImGui.GetWindowDrawList();
        var rounding = 6f * unit;
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, size);
        var hovered = ImGui.IsItemHovered();

        var fill = active ? Theme.AccentDark : hovered ? Theme.FrameHover : Theme.CardBg;
        draw.AddRectFilled(pos, pos + size, ImGui.GetColorU32(fill), rounding);
        draw.AddRect(pos, pos + size, ImGui.GetColorU32(active ? Theme.Accent : Theme.CardBorder), rounding, ImDrawFlags.None, active ? 2f * unit : 1f);
        var labelSize = Measure(uiFont, StrokeButtonPx * unit, label);
        DrawText(uiFont, StrokeButtonPx * unit, pos + (size - labelSize) / 2f,
            ImGui.GetColorU32(active ? Theme.Accent : hovered ? Theme.Text : Gray), label);

        if (hovered) Tooltip(tooltip);
        return clicked;
    }

    // Title, count and the tiles.
    private void DrawGrid()
    {
        using var child = ImRaii.Child("RadicalGrid", Vector2.Zero, false);
        if (!child.Success) return;

        UpdateShown();

        var start = ImGui.GetCursorScreenPos() + new Vector2(0f, 6f * unit);
        var titleSize = Measure(uiFont, TitlePx * unit, titleText);
        DrawText(uiFont, TitlePx * unit, start, ImGui.GetColorU32(ImGuiCol.Text), titleText);

        var countPx = CounterPx * unit;
        var countSize = Measure(uiFont, countPx, countText);
        var right = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
        DrawText(uiFont, countPx, new Vector2(right - countSize.X - 10f * unit, start.Y + (titleSize.Y - countSize.Y) / 2f),
                 ImGui.GetColorU32(Theme.Accent), countText);

        ImGui.Dummy(new Vector2(1f, titleSize.Y + 18f * unit));

        TextSize(BodyPx);
        using (var tiles = ImRaii.Child("RadicalTiles", Vector2.Zero, false, ImGuiWindowFlags.AlwaysVerticalScrollbar))
        {
            if (tiles.Success)
            {
                TextSize(BodyPx);
                DrawTiles();
            }
        }
    }

    // The radicals shown: all, those with the chosen stroke count, or the search results (the
    // radical, its reading in kana or romaji, or a word of its meaning).
    private void UpdateShown()
    {
        var query = search.Trim();
        if (shownFor == (query, strokes, importantOnly)) return;
        shownFor = (query, strokes, importantOnly);

        shown = query.Length > 0
            ? data.All.Where(r => r.Plain == query || r.Text == query
                                  || r.Reading.Contains(query, StringComparison.Ordinal)
                                  || r.Romaji.Contains(query, StringComparison.OrdinalIgnoreCase)
                                  || r.Meaning.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray()
            : importantOnly ? data.All.Where(r => r.Important).ToArray()
            : strokes == 0 ? data.All.ToArray()
            : data.All.Where(r => r.Strokes == strokes).ToArray();
        titleText = query.Length > 0 ? "Search" : importantOnly ? "Important radicals" : strokes == 0 ? "All radicals" : strokes == 1 ? "1 stroke" : $"{strokes} strokes";
        countText = query.Length > 0 ? $"{shown.Length} found" : $"{shown.Length} radicals";
    }

    private void DrawTiles()
    {
        if (shown.Length == 0)
        {
            ImGui.TextColored(Gray, "No radicals found.");
            return;
        }

        var gap = 3f * unit;
        var width = ImGui.GetContentRegionAvail().X;
        var tile = MathF.Floor(Math.Max(16f, (width - gap * (Columns - 1)) / Columns));
        var drawList = ImGui.GetWindowDrawList();
        var rounding = tile * 0.18f;
        var charPx = tile * 0.62f;

        // Placed by hand, so rows sit exactly one gap apart, like the columns.
        var origin = ImGui.GetCursorPos();
        var step = tile + gap;
        for (var i = 0; i < shown.Length; i++)
        {
            var r = shown[i];
            ImGui.SetCursorPos(origin + new Vector2(i % Columns * step, i / Columns * step));

            var pos = ImGui.GetCursorScreenPos();
            ImGui.PushID(r.Number);
            if (ImGui.InvisibleButton("##tile", new Vector2(tile)))
                Open(selected == r ? null : r); // clicking the open one closes the panel
            ImGui.PopID();

            var hovered = ImGui.IsItemHovered();
            if (hovered) RequestBigFont(r.Text);
            drawList.AddRectFilled(pos, pos + new Vector2(tile), ImGui.GetColorU32(hovered ? Theme.FrameHover : Theme.CardBg), rounding);
            if (selected == r)
                drawList.AddRect(pos, pos + new Vector2(tile), ImGui.GetColorU32(Theme.Accent), rounding, ImDrawFlags.None, 2f * unit);
            else
                drawList.AddRect(pos, pos + new Vector2(tile), ImGui.GetColorU32(Theme.CardBorder), rounding, ImDrawFlags.None, 1f);

            var size = Measure(uiFont, charPx, r.Text);
            DrawText(uiFont, charPx, pos + (new Vector2(tile) - size) / 2f, ImGui.GetColorU32(Theme.Text), r.Text);

            // A gold ! in the top right corner of the radicals worth learning first.
            if (r.Important)
            {
                var markPx = tile * 0.3f;
                var markSize = Measure(uiFont, markPx, "!");
                DrawText(uiFont, markPx, pos + new Vector2(tile - markSize.X - tile * 0.1f, tile * 0.04f), ImGui.GetColorU32(Theme.Accent), "!");
            }

            if (hovered) Tooltip(r.Meaning);
        }

        // Below the last row.
        ImGui.SetCursorPos(origin + new Vector2(0f, ((shown.Length + Columns - 1) / Columns) * step - gap));
        ImGui.Dummy(new Vector2(1f, 0f));
    }

    // Applied before the next frame, so the window is resized before anything is laid out.
    private void Open(Radical? r)
    {
        nextSelected = r;
        selectionChanged = true;
    }

    // The panel: the radical, its reading and meaning, then its variants, the words it creates,
    // what it first depicted and example kanji.
    private void DrawDetail(Radical r)
    {
        var width = ImGui.GetContentRegionAvail().X;
        var origin = ImGui.GetCursorScreenPos();

        // Header: strokes (and whether it is one of the most important radicals) on the left,
        // its place among the radicals with that many strokes on the right.
        TextSize(CounterPx);
        var lineStart = ImGui.GetCursorPosX();
        ImGui.TextUnformatted(detailStrokes);
        if (r.Important)
        {
            ImGui.SameLine(0f, 12f * unit);
            ImGui.TextColored(Theme.Accent, "Important");
            if (ImGui.IsItemHovered()) Tooltip("One of the radicals worth learning first: it is in many common kanji");
        }
        ImGui.SameLine(lineStart + width - ImGui.CalcTextSize(detailPlace).X);
        ImGui.TextUnformatted(detailPlace);

        // The radical, large, white and centred, placed by its ink (as the Kanji List places its kanji).
        var bigPx = BigPx * unit;
        var handle = bigFonts.TryGetValue(r.Text, out var big) && big.Available ? big : null;
        var bigSize = Measure(handle, bigPx, r.Text);
        var top = ImGui.GetCursorScreenPos().Y;
        var (inkTop, inkBottom) = InkRows(uiFont, bigPx, '国');
        if (handle != null)
            DrawText(handle, bigPx, new Vector2(origin.X + (width - bigSize.X) / 2f, top - inkTop), ImGui.GetColorU32(Theme.Text), r.Text);
        ImGui.Dummy(new Vector2(1f, inkBottom - inkTop + 10f * unit));

        // Its reading in kana, then its meaning.
        TextSize(ContentPx);
        CenteredText(r.Reading, Theme.Accent, width);
        TextSize(HeadingPx);
        CenteredText(r.Meaning, Theme.Text, width);
        TextSize(BodyPx);

        using var body = ImRaii.Child("RadicalDetailBody", Vector2.Zero, false, ImGuiWindowFlags.NoScrollbar);
        if (!body.Success) return;

        DrawVariants(r);

        Heading("Category");
        Paragraph(r.Category);

        Heading("Originally depicted");
        Paragraph(r.Depicted);

        DrawExamples(r);
        ImGui.Dummy(new Vector2(1f, 8f * unit));
    }

    // The radical and its variants: how each looks, its name, and where it sits in a kanji (a box
    // with the radical's place lit). The open one has a gold edge; clicking another opens it.
    private void DrawVariants(Radical r)
    {
        Heading("Variants");
        ImGui.Dummy(new Vector2(1f, 4f * unit));

        var draw = ImGui.GetWindowDrawList();
        var width = ImGui.GetContentRegionAvail().X;
        var tile = RowTilePx * unit;
        var icon = IconPx * unit;
        var textPx = ContentPx * unit;
        var smallPx = CounterPx * unit;
        var line = Measure(uiFont, textPx, "Ag").Y;
        var smallLine = Measure(uiFont, smallPx, "Ag").Y;

        foreach (var (v, name, where) in detailVariants)
        {
            var pos = ImGui.GetCursorScreenPos();
            ImGui.PushID(v.Number);
            if (ImGui.InvisibleButton("##variant", new Vector2(width, tile)) && v != r)
                Open(v);
            ImGui.PopID();
            var hovered = ImGui.IsItemHovered() && v != r;
            if (hovered) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);

            var rounding = tile * 0.18f;
            draw.AddRectFilled(pos, pos + new Vector2(tile), ImGui.GetColorU32(hovered ? Theme.FrameHover : Theme.Frame), rounding);
            draw.AddRect(pos, pos + new Vector2(tile), ImGui.GetColorU32(v == r ? Theme.Accent : Theme.CardBorder), rounding, ImDrawFlags.None, v == r ? 2f * unit : 1f);
            var glyphPx = tile * 0.62f;
            var glyphSize = Measure(uiFont, glyphPx, v.Text);
            DrawText(uiFont, glyphPx, pos + (new Vector2(tile) - glyphSize) / 2f, ImGui.GetColorU32(Theme.Text), v.Text);

            var textX = pos.X + tile + 14f * unit;
            var textY = pos.Y + (tile - line - Math.Max(icon, smallLine) - 4f * unit) / 2f;
            DrawText(uiFont, textPx, new Vector2(textX, textY), ImGui.GetColorU32(Theme.Text), name);
            var iconPos = new Vector2(textX, textY + line + 4f * unit);
            PositionIcon.Draw(draw, iconPos, icon, v.Position);
            DrawText(uiFont, smallPx, new Vector2(iconPos.X + icon + 8f * unit, iconPos.Y + (icon - smallLine) / 2f), ImGui.GetColorU32(Gray), where);

            ImGui.Dummy(new Vector2(1f, 6f * unit));
        }
    }

    // Kanji that use the radical: the kanji, how it is read and what it means. One in the Kanji
    // List opens there when clicked.
    private void DrawExamples(Radical r)
    {
        Heading("Examples");
        if (r.Examples.Count == 0)
        {
            Paragraph("None of the common kanji use it.");
            return;
        }

        ImGui.Dummy(new Vector2(1f, 4f * unit));
        var draw = ImGui.GetWindowDrawList();
        var width = ImGui.GetContentRegionAvail().X;
        var tile = RowTilePx * unit;
        var textPx = ContentPx * unit;
        var smallPx = CounterPx * unit;
        var line = Measure(uiFont, textPx, "Ag").Y;
        var smallLine = Measure(uiFont, smallPx, "Ag").Y;

        for (var i = 0; i < r.Examples.Count; i++)
        {
            var e = r.Examples[i];
            var inList = plugin.Kanji.Ready && plugin.Kanji.Find(e.Kanji[0]) != null;
            var pos = ImGui.GetCursorScreenPos();
            ImGui.PushID(i);
            if (ImGui.InvisibleButton("##example", new Vector2(width, tile)) && inList)
                plugin.ShowKanji(e.Kanji[0]);
            ImGui.PopID();
            var hovered = ImGui.IsItemHovered() && inList;
            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                Tooltip("Open in the Kanji List");
            }

            var rounding = tile * 0.18f;
            draw.AddRectFilled(pos, pos + new Vector2(tile), ImGui.GetColorU32(hovered ? Theme.FrameHover : Theme.Frame), rounding);
            draw.AddRect(pos, pos + new Vector2(tile), ImGui.GetColorU32(Theme.CardBorder), rounding, ImDrawFlags.None, 1f);
            var kanjiPx = tile * 0.62f;
            var kanjiSize = Measure(uiFont, kanjiPx, e.Kanji);
            DrawText(uiFont, kanjiPx, pos + (new Vector2(tile) - kanjiSize) / 2f, ImGui.GetColorU32(Theme.Text), e.Kanji);

            var textX = pos.X + tile + 14f * unit;
            var textY = pos.Y + (tile - line - smallLine - 4f * unit) / 2f;
            DrawText(uiFont, textPx, new Vector2(textX, textY), ImGui.GetColorU32(Theme.Accent), e.Reading);
            DrawText(uiFont, smallPx, new Vector2(textX, textY + line + 4f * unit), ImGui.GetColorU32(Theme.Text), e.Meaning);

            ImGui.Dummy(new Vector2(1f, 6f * unit));
        }
    }

    private void Paragraph(string text)
    {
        TextSize(ContentPx);
        ImGui.PushTextWrapPos(0f);
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
        TextSize(BodyPx);
    }

    private static void CenteredText(string text, Vector4 color, float width)
    {
        var size = ImGui.CalcTextSize(text);
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + MathF.Max(0f, (width - size.X) / 2f));
        ImGui.TextColored(color, text);
    }

    // Tooltips are separate windows, so they get the window's text size explicitly.
    private void Tooltip(string text)
    {
        ImGui.BeginTooltip();
        TextSize(BodyPx);
        ImGui.TextUnformatted(text);
        ImGui.EndTooltip();
    }

    private void Heading(string text)
    {
        ImGui.Dummy(new Vector2(1f, 8f * unit));
        TextSize(HeadingPx);
        ImGui.TextColored(Theme.Accent, text);
        TextSize(BodyPx);
        ImGui.Separator();
    }
}
