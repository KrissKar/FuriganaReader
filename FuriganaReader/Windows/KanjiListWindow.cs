using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using FuriganaReader.Core;

namespace FuriganaReader.Windows;

/// <summary>
/// The JLPT kanji, level by level, as a grid of tiles. Clicking a tile opens a panel on the right
/// with its readings, meanings and example sentences, and a button that marks it as learned.
/// Words made only of learned kanji lose their furigana in the game.
///
/// The window keeps its proportions: resizing it scales everything inside instead of adding space.
/// All text uses Noto Sans CJK (shipped with Dalamud), rasterized large and drawn smaller, so it stays
/// sharp at any zoom. The big kanji gets its own font built for that one character.
/// </summary>
public class KanjiListWindow : Window, IDisposable
{
    // Layout in unscaled units at zoom 1. The right panel is added when a kanji is open.
    private const float LeftWidth = 760f;
    private const float RightWidth = 540f;
    private const float BaseHeight = 640f;
    private const int Columns = 10;

    // The window keeps its tuned size and cannot be resized. Set to false to let a drag on its
    // edge scale everything inside (the zoom is then saved in the configuration).
    private const bool FixedSize = true;

    // Text sizes in unscaled pixels at zoom 1. Text of the same kind shares one size.
    private const float TitlePx = 32f;      // the list title
    private const float LevelButtonPx = 27f;
    private const float HeadingPx = 26f;    // Search, Readings, Meanings, Example Sentence
    private const float ContentPx = 22f;    // kunyomi/onyomi labels and readings, meanings, translations
    private const float RubyPx = 20f;       // sentence furigana, and the word a sentence shows (半日（はんにち）)
    private const float CounterPx = 20f;    // 0/79 learned, 1/79, Not yet learned, the level in the panel
    private const float BodyPx = 18f;       // anything else
    private const float ButtonPx = 21f;
    private const float SentencePx = 28f;   // furigana sits over it at ContentPx
    private const float BigKanjiPx = 140f;

    // Size the fonts are rasterized at. Text is drawn at or below this, so it is never blown up.
    private const float UiFontPx = 40f;
    private const float BigFontPx = 200f;

    // Colours from the plugin's theme (gold): learned kanji are gold tiles, the rest the card colours.
    private static readonly Vector4 Gray = Theme.TextDim;
    private static readonly Vector4 LearnedText = Theme.Accent;
    private static readonly uint LearnedFill = ImGui.ColorConvertFloat4ToU32(Theme.AccentDark);
    private static readonly uint LearnedHover = ImGui.ColorConvertFloat4ToU32(new Vector4(0.42f, 0.33f, 0.10f, 1f));

    private readonly Plugin plugin;

    private IFontHandle? uiFont;
    // Fonts for the big kanji, one character each, most recently used last. A font takes a few
    // frames to build, so one is started as soon as the mouse is over a tile; by the click it is
    // usually ready.
    private const int BigFontCacheSize = 16;
    private readonly Dictionary<char, IFontHandle> bigFonts = new();

    // Adding a font to an atlas rebuilds everything in it, and the fonts in it can drop out for a
    // frame while that happens. So the window's text font has an atlas of its own, and each big
    // kanji too: building a new big kanji never touches the rest of the window.
    private readonly IFontAtlas uiAtlas;
    private readonly Dictionary<char, IFontAtlas> bigAtlases = new();
    private readonly List<char> bigFontOrder = new();

    private int level = 5;
    private string search = string.Empty;
    private KanjiInfo? selected;
    private KanjiInfo? nextSelected;
    private bool selectionChanged;
    private char shownKanji;
    private Vector2 lastBase;
    private bool zoomDirty;
    private float unit = 1f;         // pixels per layout unit (zoom times the global scale)

    public KanjiListWindow(Plugin plugin)
        : base("Kanji List###FuriganaKanjiListWindow",
               ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoCollapse |
               (FixedSize ? ImGuiWindowFlags.NoResize : ImGuiWindowFlags.None))
    {
        this.plugin = plugin;

        var zoom = plugin.Configuration.KanjiWindowZoom;
        Size = new Vector2(LeftWidth, BaseHeight) * zoom;
        SizeCondition = ImGuiCond.Appearing;

        uiAtlas = Plugin.PluginInterface.UiBuilder.CreateFontAtlas(FontAtlasAutoRebuildMode.Async, true, "FuriganaKanjiList");
    }

    public void Dispose()
    {
        uiFont?.Dispose();
        foreach (var handle in bigFonts.Values) handle.Dispose();
        foreach (var atlas in bigAtlases.Values) atlas.Dispose();
        bigFonts.Clear();
        bigAtlases.Clear();
        uiAtlas.Dispose();
    }

    public override void OnOpen()
    {
        plugin.Kanji.EnsureLoading();
        lastBase = Vector2.Zero;
    }

    // Opening or closing the panel changes the window's width. The new size is handed to ImGui
    // before the window begins, so the frame that shows the panel already has room for it.
    public override void PreDraw()
    {
        var resize = false;
        if (selectionChanged)
        {
            resize = (selected == null) != (nextSelected == null);
            selected = nextSelected;
            selectionChanged = false;
        }

        var zoom = FixedSize ? 1f : plugin.Configuration.KanjiWindowZoom;
        Size = new Vector2(selected != null ? LeftWidth + RightWidth : LeftWidth, BaseHeight) * zoom;
        SizeCondition = resize || FixedSize ? ImGuiCond.Always : ImGuiCond.Appearing;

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
            // The title bar is drawn before Draw with whatever scale the window had last frame.
            ImGui.SetWindowFontScale(1f);
        }
    }

    private void DrawWindow()
    {
        var config = plugin.Configuration;
        KeepProportions(config);
        unit = config.KanjiWindowZoom * ImGuiHelpers.GlobalScale;

        var data = plugin.Kanji;
        if (!data.Ready)
        {
            ImGui.TextColored(Gray, data.Error != null ? $"Could not load the kanji list: {data.Error}" : "Loading the kanji list...");
            return;
        }

        uiFont ??= NotoFont(uiAtlas, UiFontPx, data.GlyphRanges);
        if (selected != null) RequestBigFont(selected.Kanji);

        using var font = uiFont.Available ? uiFont.Push() : null;
        TextSize(BodyPx);

        // Search.
        TextSize(HeadingPx);
        ImGui.TextUnformatted("Search");
        TextSize(ContentPx);
        ImGui.SetNextItemWidth(560f * unit);
        using (ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(10f, 7f) * unit))
            ImGui.InputTextWithHint("##kanjisearch", "Enter a kanji, reading or meaning to find it", ref search, 64);
        TextSize(BodyPx);
        ImGui.Separator();

        // The left side keeps exactly the width it has without the panel, so opening a kanji does
        // not make the list grow; the panel gets the rest.
        var avail = ImGui.GetContentRegionAvail();
        var leftWidth = selected != null
            ? Math.Min(avail.X, LeftWidth * unit - 2f * ImGui.GetStyle().WindowPadding.X)
            : avail.X;

        using (var left = ImRaii.Child("KanjiLeft", new Vector2(leftWidth, 0f), false))
        {
            if (left.Success)
            {
                TextSize(BodyPx);
                DrawLevels();
                ImGui.SameLine();
                DrawGrid(data);
            }
        }

        if (selected != null)
        {
            ImGui.SameLine();
            using var card = ImRaii.PushColor(ImGuiCol.ChildBg, Theme.CardBg);
            using var pad = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(16f, 14f) * unit);
            using var right = ImRaii.Child("KanjiRight", Vector2.Zero, false,
                ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.AlwaysUseWindowPadding);
            if (right.Success)
            {
                TextSize(BodyPx);
                DrawDetail(data, selected);
            }
        }
    }

    // Noto Sans CJK, which Dalamud ships, rasterized at the given size for only the given characters.
    // (Not "the default font": a user can set that to the game's bitmap font, which blurs when enlarged.)
    private static IFontHandle NotoFont(IFontAtlas atlas, float sizePx, ushort[] ranges) =>
        atlas.NewDelegateFontHandle(e =>
            e.OnPreBuild(tk => tk.AddDalamudAssetFont(
                DalamudAsset.NotoSansCjkMedium,
                new SafeFontConfig { SizePx = sizePx, GlyphRanges = ranges })));

    // Sets the size of the text drawn next in the current window, in unscaled pixels at zoom 1.
    // ImGui multiplies a child window's font scale by its parents' scales, so the size is measured
    // at scale 1 first (which still includes the parents) and corrected from there.
    private void TextSize(float px)
    {
        ImGui.SetWindowFontScale(1f);
        var current = ImGui.GetFontSize();
        ImGui.SetWindowFontScale(px * unit / Math.Max(0.01f, current));
    }

    // The big kanji is rasterized for just that character, so it is sharp at any size.
    private void RequestBigFont(char kanji)
    {
        if (bigFonts.ContainsKey(kanji))
        {
            bigFontOrder.Remove(kanji);
            bigFontOrder.Add(kanji);
            return;
        }

        var atlas = Plugin.PluginInterface.UiBuilder.CreateFontAtlas(FontAtlasAutoRebuildMode.Async, true, $"FuriganaKanji{(int)kanji:X}");
        bigAtlases[kanji] = atlas;
        bigFonts[kanji] = NotoFont(atlas, BigFontPx, new ushort[] { kanji, kanji, 0 });
        bigFontOrder.Add(kanji);

        // Drop the oldest, but never the one on screen.
        while (bigFontOrder.Count > BigFontCacheSize)
        {
            var oldest = bigFontOrder[0];
            if (oldest == selected?.Kanji) break;
            bigFontOrder.RemoveAt(0);
            bigFonts[oldest].Dispose();
            bigAtlases[oldest].Dispose();
            bigFonts.Remove(oldest);
            bigAtlases.Remove(oldest);
        }
    }


    // The window grows and shrinks as a whole. A drag on its edge changes the zoom, and the other
    // side follows; opening or closing the panel changes the width at the same zoom.
    private void KeepProportions(Configuration config)
    {
        var gs = ImGuiHelpers.GlobalScale;
        var baseSize = new Vector2(selected != null ? LeftWidth + RightWidth : LeftWidth, BaseHeight);
        if (FixedSize) config.KanjiWindowZoom = 1f;
        var size = ImGui.GetWindowSize();
        var expected = baseSize * config.KanjiWindowZoom * gs;

        var userResized = !FixedSize && baseSize == lastBase &&
                          (Math.Abs(size.X - expected.X) > 1f || Math.Abs(size.Y - expected.Y) > 1f);
        if (userResized)
        {
            var zx = size.X / (baseSize.X * gs);
            var zy = size.Y / (baseSize.Y * gs);
            var zoom = Math.Abs(size.X - expected.X) >= Math.Abs(size.Y - expected.Y) ? zx : zy;
            config.KanjiWindowZoom = Math.Clamp(zoom, 0.6f, 2.5f);
            zoomDirty = true;
        }

        lastBase = baseSize;
        expected = baseSize * config.KanjiWindowZoom * gs;
        if (Math.Abs(size.X - expected.X) > 1f || Math.Abs(size.Y - expected.Y) > 1f)
            ImGui.SetWindowSize(expected);

        if (zoomDirty && !ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            zoomDirty = false;
            config.Save();
        }
    }

    // The level buttons on the left.
    private void DrawLevels()
    {
        using var child = ImRaii.Child("KanjiLevels", new Vector2(240f * unit, 0f), false);
        if (!child.Success) return;
        TextSize(LevelButtonPx);

        ImGui.Dummy(new Vector2(1f, 16f * unit));
        var searching = search.Trim().Length > 0;
        var width = ImGui.GetContentRegionAvail().X - 10f * unit;

        for (var n = 5; n >= 1; n--)
        {
            var active = !searching && level == n;
            var kanji = plugin.Kanji.Level(n);
            var learned = kanji.Count(k => Plugin.Known.IsLearned(k.Kanji));
            if (LevelItem($"###level{n}", $"JLPT N{n}", $"{learned}/{kanji.Count}", active, new Vector2(width, 42f * unit)))
            {
                level = n;
                search = string.Empty;
            }

            ImGui.Dummy(new Vector2(1f, 2f * unit));
        }
    }

    // A level in the list on the left: its name, its learned count on the right, a rounded
    // highlight with a gold bar while chosen (like the settings window's sidebar).
    private bool LevelItem(string id, string name, string count, bool active, Vector2 size)
    {
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, size);
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        var rounding = 8f * unit;

        if (active)
        {
            draw.AddRectFilled(pos, pos + size, ImGui.GetColorU32(Theme.AccentDark), rounding);
            draw.AddRectFilled(pos + new Vector2(0f, 9f * unit), pos + new Vector2(4f * unit, size.Y - 9f * unit), ImGui.GetColorU32(Theme.Accent), 2f * unit);
        }
        else if (hovered)
        {
            draw.AddRectFilled(pos, pos + size, ImGui.GetColorU32(Theme.FrameHover), rounding);
        }

        var nameSize = ImGui.CalcTextSize(name);
        draw.AddText(pos + new Vector2(16f * unit, (size.Y - nameSize.Y) / 2f),
            ImGui.GetColorU32(active || hovered ? Theme.Text : Theme.TextDim), name);

        var small = Measure(uiFont, CounterPx * unit, count);
        DrawText(uiFont, CounterPx * unit, pos + new Vector2(size.X - small.X - 12f * unit, (size.Y - small.Y) / 2f),
            ImGui.GetColorU32(active ? Theme.Accent : Theme.TextDim), count);
        return clicked;
    }

    // A rounded gold button with dark text, at a given size (the main actions of this window).
    private static bool GoldButton(string label, Vector2 size)
    {
        using var colors = ImRaii.PushColor(ImGuiCol.Button, Theme.Accent)
            .Push(ImGuiCol.ButtonHovered, Theme.AccentHover)
            .Push(ImGuiCol.ButtonActive, Theme.AccentDark)
            .Push(ImGuiCol.Text, Theme.AccentText);
        return ImGui.Button(label, size);
    }

    // Title, learned count and the tiles of the chosen level (or the search results).
    private void DrawGrid(KanjiData data)
    {
        using var child = ImRaii.Child("KanjiGrid", Vector2.Zero, false);
        if (!child.Success) return;

        var query = search.Trim();
        var list = query.Length > 0 ? Search(data, query) : data.Level(level);
        var title = query.Length > 0 ? "Search" : $"JLPT N{level}";
        var learnedCount = list.Count(k => Plugin.Known.IsLearned(k.Kanji));

        // Title on the left, count on the right, sharing a baseline.
        var start = ImGui.GetCursorScreenPos() + new Vector2(0f, 6f * unit);
        var titleSize = Measure(uiFont, TitlePx * unit, title);
        DrawText(uiFont, TitlePx * unit, start, ImGui.GetColorU32(ImGuiCol.Text), title);

        var count = query.Length > 0 ? $"{list.Count} found" : $"{learnedCount}/{list.Count} learned";
        var countPx = CounterPx * unit;
        var countSize = Measure(uiFont, countPx, count);
        var right = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
        DrawText(uiFont, countPx, new Vector2(right - countSize.X - 10f * unit, start.Y + (titleSize.Y - countSize.Y) / 2f),
                 ImGui.GetColorU32(Theme.Accent), count);

        ImGui.Dummy(new Vector2(1f, titleSize.Y + 18f * unit));

        // The tiles scroll; the button to mark the whole level stays below them.
        TextSize(BodyPx);
        var bottom = query.Length > 0 ? 0f : 36f * unit + ImGui.GetStyle().ItemSpacing.Y + 8f * unit;
        // The scrollbar's track is always there: if it came and went, the tiles would change size
        // with it, and a list right at the edge would flicker between the two every frame.
        using (var tiles = ImRaii.Child("KanjiTiles", new Vector2(0f, -bottom), false, ImGuiWindowFlags.AlwaysVerticalScrollbar))
        {
            if (tiles.Success)
            {
                TextSize(BodyPx);
                DrawTiles(list);
            }
        }

        if (query.Length == 0 && list.Count > 0)
            DrawLevelButton(list, learnedCount);
    }

    private void DrawTiles(IReadOnlyList<KanjiInfo> list)
    {
        if (list.Count == 0)
        {
            ImGui.TextColored(Gray, "No kanji found.");
            return;
        }

        var gap = 8f * unit;
        var width = ImGui.GetContentRegionAvail().X;   // already without the (always shown) scrollbar
        var tile = MathF.Floor(Math.Max(16f, (width - gap * (Columns - 1)) / Columns));
        var drawList = ImGui.GetWindowDrawList();
        var rounding = tile * 0.18f;
        var kanjiPx = tile * 0.62f;

        for (var i = 0; i < list.Count; i++)
        {
            var info = list[i];
            if (i % Columns != 0) ImGui.SameLine(0f, gap);
            else if (i > 0) ImGui.Dummy(new Vector2(1f, gap - ImGui.GetStyle().ItemSpacing.Y));

            var pos = ImGui.GetCursorScreenPos();
            if (ImGui.InvisibleButton($"##tile{info.Kanji}", new Vector2(tile, tile)))
            {
                // Clicking the open kanji again closes the panel. Applied before the next frame, so the
                // window is resized before anything is laid out for the new width.
                nextSelected = selected == info ? null : info;
                selectionChanged = true;
            }

            var hovered = ImGui.IsItemHovered();
            if (hovered) RequestBigFont(info.Kanji); // start building its big font before the click
            var learned = Plugin.Known.IsLearned(info.Kanji);
            var fill = learned
                ? (hovered ? LearnedHover : LearnedFill)
                : ImGui.GetColorU32(hovered ? Theme.FrameHover : Theme.CardBg);

            drawList.AddRectFilled(pos, pos + new Vector2(tile), fill, rounding);
            if (selected == info)
                drawList.AddRect(pos, pos + new Vector2(tile), ImGui.GetColorU32(Theme.Accent), rounding, ImDrawFlags.None, 2f * unit);
            else
                drawList.AddRect(pos, pos + new Vector2(tile), ImGui.GetColorU32(learned ? Theme.AccentDark : Theme.CardBorder), rounding, ImDrawFlags.None, 1f);

            var text = info.Kanji.ToString();
            var size = Measure(uiFont, kanjiPx, text);
            DrawText(uiFont, kanjiPx, pos + (new Vector2(tile) - size) / 2f,
                ImGui.GetColorU32(learned ? Theme.AccentHover : Theme.Text), text);

            if (hovered && info.Meanings.Length > 0)
                Tooltip(string.Join(", ", info.Meanings.Take(3)));
        }
    }

    // Marks every kanji of the level as learned (or not). Ctrl must be held, so a stray click
    // does not change a whole level.
    private void DrawLevelButton(IReadOnlyList<KanjiInfo> list, int learnedCount)
    {
        ImGui.Dummy(new Vector2(1f, 4f * unit));
        var all = learnedCount == list.Count;
        var ctrl = ImGui.GetIO().KeyCtrl;

        TextSize(ButtonPx);
        using (ImRaii.Disabled(!ctrl))
        {
            var label = all ? $"Mark all of N{level} as not learned" : $"Mark all of N{level} as learned";
            if (GoldButton(label, new Vector2(ImGui.CalcTextSize(label).X + 30f * unit, 36f * unit)))
                Plugin.Known.SetMany(list.Select(k => k.Kanji), !all);
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            Tooltip(ctrl ? "Changes every kanji in this level" : "Hold Ctrl to use");
        TextSize(BodyPx);
    }

    // The panel on the right: the kanji, its readings, meanings and example sentences.
    private void DrawDetail(KanjiData data, KanjiInfo info)
    {
        var levelList = data.Level(info.Level);
        var learned = Plugin.Known.IsLearned(info.Kanji);
        var width = ImGui.GetContentRegionAvail().X;
        var origin = ImGui.GetCursorScreenPos();
        var textColor = ImGui.GetColorU32(ImGuiCol.Text);

        // Header: level on the left, place in the level on the right.
        TextSize(CounterPx);
        ImGui.TextUnformatted($"JLPT N{info.Level}");
        var place = $"{info.Index + 1}/{levelList.Count}";
        ImGui.SameLine(ImGui.GetCursorPosX() + width - ImGui.CalcTextSize(place).X);
        ImGui.TextUnformatted(place);

        // The kanji, large and centred, with its state below. Drawn with the regular font until the
        // one made for it is ready.
        var bigPx = BigKanjiPx * unit;
        var kanji = info.Kanji.ToString();
        // Until its font is ready (a frame or two) the kanji is left out rather than drawn blurry.
        var handle = bigFonts.TryGetValue(info.Kanji, out var big) && big.Available ? big : null;
        var bigSize = Measure(handle, bigPx, kanji);
        // The font's line is much taller than the glyph (room for accents above and descenders
        // below). The kanji is placed by where its ink actually is, so the text under it sits close.
        // The box is the same for every kanji (measured on 国 with the regular font), so the text
        // below never moves when switching kanji or while a big font is still being built.
        var top = ImGui.GetCursorScreenPos().Y;
        var (inkTop, inkBottom) = InkRows(uiFont, bigPx, '国');
        if (handle != null) // its space is kept either way (measured with the same font at its small size)
            DrawText(handle, bigPx, new Vector2(origin.X + (width - bigSize.X) / 2f, top - inkTop), textColor, kanji);
        ImGui.Dummy(new Vector2(1f, inkBottom - inkTop + 6f * unit));

        var state = learned ? "Learned" : "Not yet learned";
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (width - ImGui.CalcTextSize(state).X) / 2f);
        ImGui.TextColored(learned ? LearnedText : Gray, state);
        TextSize(BodyPx);

        // Everything below scrolls if it does not fit; the button stays at the bottom.
        var buttonHeight = 34f * unit;
        var buttonArea = buttonHeight + 16f * unit;
        // No scroll bar (the mouse wheel still scrolls): one that comes and goes with the length of
        // the content would change the width and make the text reflow between kanji.
        using (var body = ImRaii.Child("KanjiDetailBody", new Vector2(0f, -buttonArea), false, ImGuiWindowFlags.NoScrollbar))
        {
            if (body.Success)
            {
                if (shownKanji != info.Kanji)
                {
                    ImGui.SetScrollY(0f); // a new kanji starts at the top
                    shownKanji = info.Kanji;
                }

                TextSize(BodyPx);
                DrawReadings(info);
                DrawMeanings(info);
                DrawExamples(info);
            }
        }

        // Hide / show furigana for this kanji.
        ImGui.Dummy(new Vector2(1f, 8f * unit));
        TextSize(ButtonPx);
        var label = learned ? "Show Furigana" : "Hide Furigana";
        var buttonSize = new Vector2(180f * unit, buttonHeight);
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (width - buttonSize.X) / 2f);
        if (GoldButton(label, buttonSize))
            Plugin.Known.Set(info.Kanji, !learned);

        if (ImGui.IsItemHovered())
            Tooltip(learned
                ? "Marks this kanji as not learned; its words get furigana again"
                : "Marks this kanji as learned; words made only of learned kanji lose their furigana");
    }

    // Tooltips are separate windows, so they get the window's text size explicitly.
    private void Tooltip(string text)
    {
        ImGui.BeginTooltip();
        TextSize(BodyPx);
        ImGui.PushTextWrapPos(420f * unit);
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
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

    private void DrawReadings(KanjiInfo info)
    {
        Heading("Readings");

        using var table = ImRaii.Table("KanjiReadings", 2, ImGuiTableFlags.BordersInnerV);
        if (!table.Success) return;

        TextSize(ContentPx);
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.TextColored(Gray, "Kunyomi");
        foreach (var r in info.Kun)
            DrawKun(r);
        if (info.Kun.Length == 0) ImGui.TextColored(Gray, "-");

        ImGui.TableNextColumn();
        ImGui.TextColored(Gray, "Onyomi");
        foreach (var r in info.On)
            ImGui.TextUnformatted(TextUtil.ToKatakana(r));
        if (info.On.Length == 0) ImGui.TextColored(Gray, "-");
    }

    // A kun reading like なが.い: the part after the dot is okurigana (written in kana after the
    // kanji), shown dimmer. A dash marks a prefix or suffix reading.
    private static void DrawKun(string reading)
    {
        var text = reading.Replace('-', '～');
        var dot = text.IndexOf('.');
        if (dot < 0)
        {
            ImGui.TextUnformatted(text);
            return;
        }

        ImGui.TextUnformatted(text[..dot]);
        ImGui.SameLine(0f, 0f);
        ImGui.TextColored(Gray, text[(dot + 1)..]);
    }

    private void DrawMeanings(KanjiInfo info)
    {
        Heading("Meanings");
        if (info.Meanings.Length == 0)
        {
            ImGui.TextColored(Gray, "-");
            return;
        }

        TextSize(ContentPx);
        for (var i = 0; i < info.Meanings.Length; i++)
            ImGui.TextWrapped($"{i + 1}. {info.Meanings[i]}");
        TextSize(BodyPx);
    }

    private void DrawExamples(KanjiInfo info)
    {
        Heading(info.Examples.Length > 1 ? "Example Sentences" : "Example Sentence");

        if (info.Examples.Length == 0)
        {
            ImGui.TextColored(Gray, "No example sentence for this kanji yet.");
            return;
        }

        foreach (var ex in info.Examples)
        {
            ImGui.Dummy(new Vector2(1f, 8f * unit));
            DrawSentence(ex.Japanese);

            TextSize(ContentPx);
            var width = ImGui.GetContentRegionAvail().X;
            var en = ex.English;
            var enWidth = ImGui.CalcTextSize(en).X;
            if (enWidth < width)
            {
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (width - enWidth) / 2f);
                ImGui.TextUnformatted(en);
            }
            else
            {
                ImGui.TextWrapped(en);
            }

            TextSize(RubyPx);
            var word = $"{ex.Word}（{ex.WordReading}）";
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (width - ImGui.CalcTextSize(word).X) / 2f);
            ImGui.TextColored(Gray, word);
            TextSize(BodyPx);
            ImGui.Dummy(new Vector2(1f, 4f * unit));
        }
    }

    // A Japanese sentence with furigana over its kanji, centred and wrapped at word boundaries.
    // Readings of words made only of learned kanji are left out, as in the game.
    private void DrawSentence(string sentence)
    {
        var furigana = plugin.Furigana;
        if (!furigana.TryGetCached(sentence, out var tokens))
        {
            // Readings are worked out in the background; show the plain sentence until then.
            furigana.Request(sentence);
            tokens = new[] { new Token(string.Empty, sentence, null, string.Empty) };
        }

        var hidden = Plugin.Known.HiddenTokens(tokens);
        var textPx = SentencePx * unit;
        var rubyPx = RubyPx * unit;
        var width = ImGui.GetContentRegionAvail().X;

        // Break the tokens into lines that fit.
        var lines = new List<List<int>> { new() };
        var lineWidths = new List<float> { 0f };
        for (var i = 0; i < tokens.Length; i++)
        {
            var w = Measure(uiFont, textPx, tokens[i].Surface).X;
            if (lines[^1].Count > 0 && lineWidths[^1] + w > width)
            {
                lines.Add(new List<int>());
                lineWidths.Add(0f);
            }

            lines[^1].Add(i);
            lineWidths[^1] += w;
        }

        var textColor = ImGui.GetColorU32(ImGuiCol.Text);
        var rubyColor = ImGui.GetColorU32(new Vector4(0.8f, 0.8f, 0.8f, 1f));
        var lineHeight = rubyPx + textPx * 1.25f;

        for (var l = 0; l < lines.Count; l++)
        {
            var pos = ImGui.GetCursorScreenPos();
            var x = pos.X + Math.Max(0f, (width - lineWidths[l]) / 2f);
            var y = pos.Y + rubyPx;

            foreach (var i in lines[l])
            {
                var t = tokens[i];
                DrawText(uiFont, textPx, new Vector2(x, y), textColor, t.Surface);

                if (t.Ruby != null && !(hidden?[i] ?? false))
                {
                    var prefixW = Measure(uiFont, textPx, t.Prefix).X;
                    var bodyW = Measure(uiFont, textPx, t.Body).X;
                    var rubyW = Measure(uiFont, rubyPx, t.Ruby).X;
                    var center = x + prefixW + bodyW / 2f;
                    DrawText(uiFont, rubyPx, new Vector2(center - rubyW / 2f, y - rubyPx), rubyColor, t.Ruby);
                }

                x += Measure(uiFont, textPx, t.Surface).X;
            }

            ImGui.Dummy(new Vector2(width, lineHeight));
        }
    }

    private static List<KanjiInfo> Search(KanjiData data, string query)
    {
        var kana = TextUtil.ToHiragana(query);
        var results = new List<KanjiInfo>();

        foreach (var k in data.All)
        {
            if (query.Contains(k.Kanji) ||
                k.On.Any(r => r.StartsWith(kana, StringComparison.Ordinal)) ||
                k.Kun.Any(r => r.Replace(".", string.Empty).Replace("-", string.Empty).StartsWith(kana, StringComparison.Ordinal)) ||
                k.Meanings.Any(m => m.Contains(query, StringComparison.OrdinalIgnoreCase)))
            {
                results.Add(k);
            }
        }

        return results;
    }

    // Text in one of this window's fonts at any pixel size. Falls back to the current font while
    // the font is still being built.
    private static void DrawText(IFontHandle? handle, float px, Vector2 pos, uint color, string text)
    {
        using (handle is { Available: true } ? handle.Push() : null)
            ImGui.GetWindowDrawList().AddText(ImGui.GetFont(), px, pos, color, text);
    }

    // Where the ink of a character starts and ends, measured down from the top of its line, at px.
    private static unsafe (float Top, float Bottom) InkRows(IFontHandle? handle, float px, char c)
    {
        using (handle is { Available: true } ? handle.Push() : null)
        {
            var font = ImGui.GetFont();
            var glyph = font.FindGlyph(c);
            if (glyph == null || font.FontSize <= 0f) return (0f, px);

            var scale = px / font.FontSize;
            return (glyph->Y0 * scale, glyph->Y1 * scale);
        }
    }

    private static Vector2 Measure(IFontHandle? handle, float px, string text)
    {
        if (text.Length == 0) return Vector2.Zero;

        using (handle is { Available: true } ? handle.Push() : null)
        {
            // CalcTextSize works at the font's size times the window's font scale.
            var size = ImGui.CalcTextSize(text);
            return size * (px / Math.Max(1f, ImGui.GetFontSize()));
        }
    }
}
