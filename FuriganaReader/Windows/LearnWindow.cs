using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Windowing;
using FuriganaReader.Core;

namespace FuriganaReader.Windows;

/// <summary>
/// The Learn window, in the shared gold look: a toggle between hiragana and katakana at the top,
/// the chosen script's chart below it.
///
/// Each script has three charts (gojūon, dakuten, yōon), laid out the way Japanese is written:
/// each column read top to bottom, the columns from right to left. Each tile shows a kana and
/// its romaji; the romaji can be hidden to test yourself. Clicking a tile shows it large with notes
/// on how it is read and an example word. The same cell stays chosen when switching between
/// hiragana and katakana, so the two scripts can be compared.
///
/// Japanese text uses Noto Sans CJK (shipped with Dalamud), built once for only the characters
/// the charts use.
/// </summary>
public class LearnWindow : Window, IDisposable
{
    private static readonly Vector2 WindowSize = new(960f, 620f);
    private const float DetailWidth = 290f;
    private const float TileFontPx = 26f;

    // Index 2 (particles) has a window of its own; the kana window toggles between 0 and 1.
    private static readonly string[] Sections = ["Hiragana", "Katakana", "Particles"];
    private static readonly string[] SectionIcons = [FontAwesomeIcon.Feather.ToIconString(), FontAwesomeIcon.PenNib.ToIconString()];
    private static readonly string[] SectionDescriptions =
    [
        "The main Japanese alphabet. Every sound in the language can be written in hiragana.",
        "The same sounds in sharper shapes, used mostly for words from other languages and for names.",
        "Small words after a word that show its job in the sentence. Learn these and you can start putting sentences together yourself.",
    ];

    private readonly IFontAtlas atlas;
    private readonly IFontHandle textFont;
    private readonly IFontHandle wordFont;
    private readonly IFontHandle tileFont;
    private readonly IFontHandle bigFont;

    private int section;
    private int chart;
    private int row;
    private int col;
    private int particle;
    private bool showRomaji = true;

    private readonly bool particlesOnly;

    /// <summary>The kana window (hiragana and katakana), or with <paramref name="particles"/> the particles window.</summary>
    public LearnWindow(Plugin plugin, bool particles = false)
        : base(particles ? "Particles###FuriganaParticlesWindow" : "Kana###FuriganaLearnWindow")
    {
        particlesOnly = particles;
        if (particles) section = 2;
        Size = WindowSize;
        SizeCondition = ImGuiCond.Always;

        // Ranges: Latin text for the notes, then every Japanese character the charts use.
        var ranges = new List<ushort> { 0x20, 0x7E, 0xA0, 0x17F, 0x2010, 0x2027, 0x3000, 0x303F };
        foreach (var ch in Kana.AllCharacters().Concat(Particles.AllCharacters()).Distinct()) { ranges.Add(ch); ranges.Add(ch); }
        ranges.Add(0);
        var allChars = ranges.ToArray();
        ushort[] kanaOnly = [0x3041, 0x30FC, 0];

        atlas = Plugin.PluginInterface.UiBuilder.CreateFontAtlas(FontAtlasAutoRebuildMode.Async, true, particles ? "FuriganaParticles" : "FuriganaLearn");
        textFont = Noto(atlas, 16f, allChars);
        wordFont = Noto(atlas, 26f, allChars);
        tileFont = Noto(atlas, TileFontPx, kanaOnly);
        bigFont = Noto(atlas, 110f, kanaOnly);

    }

    public void Dispose() => atlas.Dispose();

    private static IFontHandle Noto(IFontAtlas atlas, float sizePx, ushort[] ranges) =>
        atlas.NewDelegateFontHandle(e =>
            e.OnPreBuild(tk => tk.AddDalamudAssetFont(
                DalamudAsset.NotoSansCjkMedium,
                new SafeFontConfig { SizePx = sizePx, GlyphRanges = ranges })));

    public override void PreDraw()
    {
        Flags = ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
        Theme.Push();
    }

    public override void PostDraw() => Theme.Pop();

    public override void Draw() => DrawSection(section switch { 0 => Kana.Hiragana, 1 => Kana.Katakana, _ => null });

    // The header row and descriptions, then the kana charts (charts given) or the particles.
    private void DrawSection(KanaChart[]? charts)
    {
        // Hiragana / katakana on the left; the romaji switch and the chart choice on the right.
        var startX = ImGui.GetCursorPosX();
        var startY = ImGui.GetCursorPosY();
        var width = ImGui.GetContentRegionAvail().X;
        var rowHeight = ImGui.GetFrameHeight() + 10f;
        if (particlesOnly)
        {
            using (Theme.HeaderFont?.Push())
            {
                ImGui.SetCursorPosY(startY + (rowHeight - ImGui.GetTextLineHeight()) / 2f);
                ImGui.TextUnformatted("Particles");
            }
            ImGui.SetCursorPosY(startY + rowHeight + ImGui.GetStyle().ItemSpacing.Y);
        }
        else
        {
            Theme.IconSegmented("##script", SectionIcons, Sections[..2], ref section);
        }
        var belowTop = ImGui.GetCursorPosY();

        var names = charts?.Select(c => c.Name).ToArray() ?? [];
        var segWidth = 0f;
        if (names.Length > 0)
            using (textFont.Available ? textFont.Push() : null)
                segWidth = names.Sum(n => ImGui.CalcTextSize(n).X + 24f) + 4f + 24f;
        var switchLabel = "Romaji";
        var switchWidth = ImGui.CalcTextSize(switchLabel).X + 8f + ImGui.GetFrameHeight() * 1.8f;

        ImGui.SetCursorPos(new Vector2(startX + width - segWidth - switchWidth, startY + (rowHeight - ImGui.GetFrameHeight()) / 2f));
        ImGui.AlignTextToFramePadding();
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.TextDim);
        ImGui.TextUnformatted(switchLabel);
        ImGui.PopStyleColor();
        ImGui.SameLine(0f, 8f);
        Theme.Switch("##romaji", ref showRomaji);

        if (charts != null)
        using (textFont.Available ? textFont.Push() : null)
        {
            ImGui.SetCursorPos(new Vector2(startX + width - segWidth + 24f, startY + (rowHeight - ImGui.GetFrameHeight()) / 2f));
            if (Theme.Segmented("##chart", names, ref chart))
            {
                row = 0;
                col = 0;
                if (charts[chart].Cells[0, 0] == null) col = 1;
            }
        }

        ImGui.SetCursorPos(new Vector2(startX, belowTop + 4f));
        using (textFont.Available ? textFont.Push() : null)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.TextDim);
            ImGui.TextWrapped(SectionDescriptions[section]);
            if (charts != null) ImGui.TextWrapped(charts[chart].Description);
            ImGui.PopStyleColor();
        }
        ImGui.Dummy(new Vector2(0f, 4f));

        if (charts == null)
        {
            DrawParticles();
            return;
        }

        var current = charts[chart];
        row = Math.Clamp(row, 0, current.Rows.Length - 1);
        col = Math.Clamp(col, 0, current.Columns.Length - 1);

        // The chart on the left, the chosen kana on the right.
        var avail = ImGui.GetContentRegionAvail();
        PanelBegin("##chartpanel", new Vector2(avail.X - DetailWidth - 14f, avail.Y));
        DrawChart(current);
        PanelEnd();

        ImGui.SameLine(0f, 14f);
        PanelBegin("##detailpanel", new Vector2(DetailWidth, avail.Y));
        DrawDetail(current.Cells[row, col]);
        PanelEnd();
    }

    private static void PanelBegin(string id, Vector2 size, bool scroll = false)
    {
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Theme.CardBg);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(16f, 14f));
        ImGui.BeginChild(id, size, false, ImGuiWindowFlags.AlwaysUseWindowPadding |
            (scroll ? ImGuiWindowFlags.None : ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse));
    }

    private static void PanelEnd()
    {
        ImGui.EndChild();
        ImGui.PopStyleVar();
        ImGui.PopStyleColor();
    }

    // The chart the way Japanese is written: one column per consonant, read top to bottom,
    // the columns going from right to left. The consonants are on top, the vowels on the right.
    private void DrawChart(KanaChart current)
    {
        var draw = ImGui.GetWindowDrawList();
        var origin = ImGui.GetCursorScreenPos();
        var avail = ImGui.GetContentRegionAvail();
        const float labelWidth = 30f;
        const float gap = 5f;
        var headerHeight = ImGui.GetTextLineHeight() + 6f;

        var groups = current.Rows.Length;     // columns on screen
        var vowels = current.Columns.Length;  // rows on screen
        var tileW = Math.Min(80f, (avail.X - labelWidth) / groups - gap);
        var tileH = Math.Min(62f, (avail.Y - headerHeight) / vowels - gap);
        var gridWidth = groups * (tileW + gap) + labelWidth;
        origin.X += Math.Max(0f, (avail.X - gridWidth) / 2f);
        var right = origin.X + groups * (tileW + gap);  // where the vowel labels start

        // The consonant and vowel labels are romaji too, so they hide with it.
        var dim = ImGui.GetColorU32(showRomaji ? Theme.TextDim : Vector4.Zero);
        for (var v = 0; v < vowels; v++)
        {
            var label = current.Columns[v];
            var size = ImGui.CalcTextSize(label);
            draw.AddText(new Vector2(right + 4f, origin.Y + headerHeight + v * (tileH + gap) + (tileH - size.Y) / 2f), dim, label);
        }

        for (var g = 0; g < groups; g++)
        {
            var x = right - (g + 1) * (tileW + gap);
            var label = current.Rows[g];
            var labelSize = ImGui.CalcTextSize(label);
            draw.AddText(new Vector2(x + (tileW - labelSize.X) / 2f, origin.Y), dim, label);

            for (var v = 0; v < vowels; v++)
            {
                var cell = current.Cells[g, v];
                if (cell == null) continue;

                var pos = new Vector2(x, origin.Y + headerHeight + v * (tileH + gap));
                ImGui.SetCursorScreenPos(pos);
                if (ImGui.InvisibleButton($"##tile{g}_{v}", new Vector2(tileW, tileH)))
                {
                    row = g;
                    col = v;
                }

                var chosen = row == g && col == v;
                var hovered = ImGui.IsItemHovered();
                var fill = chosen ? Theme.AccentDark : hovered ? Theme.FrameHover : Theme.Frame;
                draw.AddRectFilled(pos, pos + new Vector2(tileW, tileH), ImGui.GetColorU32(fill), 7f);
                if (chosen)
                    draw.AddRect(pos, pos + new Vector2(tileW, tileH), ImGui.GetColorU32(Theme.Accent), 7f, ImDrawFlags.None, 2f);

                // The kana in the middle (a little higher when the romaji is shown under it),
                // drawn smaller when it is too wide for the tile (two-character yōon).
                var romajiSize = showRomaji ? ImGui.CalcTextSize(cell.Romaji) : Vector2.Zero;
                using (tileFont.Available ? tileFont.Push() : null)
                {
                    var full = ImGui.CalcTextSize(cell.Kana) * (TileFontPx / Math.Max(1f, ImGui.GetFontSize()));
                    var px = TileFontPx * Math.Min(1f, (tileW - 8f) / Math.Max(1f, full.X));
                    var kanaSize = full * (px / TileFontPx);
                    var kanaY = showRomaji
                        ? pos.Y + (tileH - romajiSize.Y - kanaSize.Y * 0.8f) / 2f - kanaSize.Y * 0.1f
                        : pos.Y + (tileH - kanaSize.Y) / 2f;
                    draw.AddText(ImGui.GetFont(), px, new Vector2(pos.X + (tileW - kanaSize.X) / 2f, kanaY),
                        ImGui.GetColorU32(chosen ? Theme.AccentHover : Theme.Text), cell.Kana);
                }
                if (showRomaji)
                    draw.AddText(new Vector2(pos.X + (tileW - romajiSize.X) / 2f, pos.Y + tileH - romajiSize.Y - 3f),
                        ImGui.GetColorU32(chosen ? Theme.Accent : Theme.TextDim), cell.Romaji);
            }
        }
    }

    private void DrawDetail(KanaInfo? cell)
    {
        if (cell == null) return;
        var width = ImGui.GetContentRegionAvail().X;
        var draw = ImGui.GetWindowDrawList();

        // The kana, large.
        var top = ImGui.GetCursorScreenPos();
        const float boxHeight = 150f;
        using (bigFont.Available ? bigFont.Push() : null)
        {
            var size = ImGui.CalcTextSize(cell.Kana);
            draw.AddText(top + new Vector2((width - size.X) / 2f, (boxHeight - size.Y) / 2f), ImGui.GetColorU32(Theme.Text), cell.Kana);
        }
        ImGui.Dummy(new Vector2(width, boxHeight));

        // Its romaji, then the same sound in the other script (a link that switches to it).
        using (Theme.HeaderFont?.Push())
        {
            var size = ImGui.CalcTextSize(cell.Romaji);
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (width - size.X) / 2f);
            ImGui.TextColored(Theme.Accent, cell.Romaji);
        }

        var other = section == 0 ? Kana.ToKatakana(cell.Kana) : Kana.ToHiragana(cell.Kana);
        var otherName = section == 0 ? "Katakana" : "Hiragana";
        using (textFont.Available ? textFont.Push() : null)
        {
            var link = $"{otherName}  {other}";
            var size = ImGui.CalcTextSize(link);
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (width - size.X) / 2f);
            var pos = ImGui.GetCursorScreenPos();
            if (ImGui.InvisibleButton("##otherscript", size))
                section = section == 0 ? 1 : 0;
            var hovered = ImGui.IsItemHovered();
            if (hovered) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            draw.AddText(pos, ImGui.GetColorU32(hovered ? Theme.AccentHover : Theme.TextDim), link);
        }

        ImGui.Dummy(new Vector2(0f, 4f));
        Line(width);

        using (textFont.Available ? textFont.Push() : null)
        {
            if (cell.Note != null)
            {
                ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width);
                ImGui.TextWrapped(cell.Note);
                ImGui.PopTextWrapPos();
                ImGui.Dummy(new Vector2(0f, 4f));
            }

            if (cell.Word == null) return;

            ImGui.PushStyleColor(ImGuiCol.Text, Theme.TextDim);
            ImGui.TextUnformatted("EXAMPLE");
            ImGui.PopStyleColor();
        }

        // The word with this kana picked out in gold.
        using (wordFont.Available ? wordFont.Push() : null)
        {
            // A hiragana chart can show a katakana example (みゅ in ミュージック).
            var kana = cell.Kana;
            var at = cell.Word.IndexOf(kana, StringComparison.Ordinal);
            if (at < 0)
            {
                kana = Kana.ToKatakana(cell.Kana);
                at = cell.Word.IndexOf(kana, StringComparison.Ordinal);
            }
            if (at < 0)
            {
                ImGui.TextUnformatted(cell.Word);
            }
            else
            {
                var parts = new[] { cell.Word[..at], kana, cell.Word[(at + kana.Length)..] };
                var first = true;
                for (var i = 0; i < 3; i++)
                {
                    if (parts[i].Length == 0) continue;
                    if (!first) ImGui.SameLine(0f, 0f);
                    ImGui.TextColored(i == 1 ? Theme.Accent : Theme.Text, parts[i]);
                    first = false;
                }
            }
        }

        using (textFont.Available ? textFont.Push() : null)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.TextDim);
            ImGui.TextUnformatted(Kana.RomanizeWithReading(cell.Word));
            ImGui.PopStyleColor();
            if (cell.Written != null)
            {
                ImGui.PushStyleColor(ImGuiCol.Text, Theme.TextDim);
                ImGui.TextUnformatted("Written");
                ImGui.PopStyleColor();
                ImGui.SameLine();
                ImGui.TextUnformatted(cell.Written);
            }
            if (cell.Meaning != null)
            {
                ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width);
                ImGui.TextWrapped(cell.Meaning);
                ImGui.PopTextWrapPos();
            }
        }
    }

    // ---- Particles ----

    private void DrawParticles()
    {
        var avail = ImGui.GetContentRegionAvail();
        PanelBegin("##particlelist", new Vector2(DetailWidth, avail.Y));
        DrawParticleGrid();
        PanelEnd();

        // The detail scrolls when its examples run long.
        ImGui.SameLine(0f, 14f);
        PanelBegin("##particledetail", new Vector2(avail.X - DetailWidth - 14f, avail.Y), true);
        DrawParticleDetail(Particles.All[particle]);
        PanelEnd();
    }

    private void DrawParticleGrid()
    {
        var draw = ImGui.GetWindowDrawList();
        var origin = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        const int columns = 3;
        const float gap = 6f;
        var tileW = (width - gap * (columns - 1)) / columns;
        const float tileH = 64f;

        for (var i = 0; i < Particles.All.Length; i++)
        {
            var p = Particles.All[i];
            var pos = origin + new Vector2(i % columns * (tileW + gap), i / columns * (tileH + gap));
            ImGui.SetCursorScreenPos(pos);
            if (ImGui.InvisibleButton("##particle" + i, new Vector2(tileW, tileH)))
                particle = i;

            var chosen = particle == i;
            var hovered = ImGui.IsItemHovered();
            draw.AddRectFilled(pos, pos + new Vector2(tileW, tileH),
                ImGui.GetColorU32(chosen ? Theme.AccentDark : hovered ? Theme.FrameHover : Theme.Frame), 7f);
            if (chosen)
                draw.AddRect(pos, pos + new Vector2(tileW, tileH), ImGui.GetColorU32(Theme.Accent), 7f, ImDrawFlags.None, 2f);

            var romajiSize = showRomaji ? ImGui.CalcTextSize(p.Romaji) : Vector2.Zero;
            using (tileFont.Available ? tileFont.Push() : null)
            {
                var size = ImGui.CalcTextSize(p.Kana);
                var y = showRomaji
                    ? pos.Y + (tileH - romajiSize.Y - size.Y * 0.8f) / 2f - size.Y * 0.1f
                    : pos.Y + (tileH - size.Y) / 2f;
                draw.AddText(new Vector2(pos.X + (tileW - size.X) / 2f, y),
                    ImGui.GetColorU32(chosen ? Theme.AccentHover : Theme.Text), p.Kana);
            }
            if (showRomaji)
                draw.AddText(new Vector2(pos.X + (tileW - romajiSize.X) / 2f, pos.Y + tileH - romajiSize.Y - 4f),
                    ImGui.GetColorU32(chosen ? Theme.Accent : Theme.TextDim), p.Romaji);
        }

        var rows = (Particles.All.Length + columns - 1) / columns;
        ImGui.SetCursorScreenPos(origin);
        ImGui.Dummy(new Vector2(width, rows * (tileH + gap)));
    }

    private void DrawParticleDetail(Particle p)
    {
        var draw = ImGui.GetWindowDrawList();
        var width = ImGui.GetContentRegionAvail().X;

        // The particle large, its romaji and its job beside it.
        var top = ImGui.GetCursorScreenPos();
        const float bigPx = 64f;
        var bigSize = Vector2.Zero;
        using (bigFont.Available ? bigFont.Push() : null)
        {
            bigSize = ImGui.CalcTextSize(p.Kana) * (bigPx / Math.Max(1f, ImGui.GetFontSize()));
            draw.AddText(ImGui.GetFont(), bigPx, top, ImGui.GetColorU32(Theme.Text), p.Kana);
        }
        var textX = top.X + bigSize.X + 18f;
        var y = top.Y + 6f;
        if (showRomaji)
        {
            using (Theme.HeaderFont?.Push())
            {
                draw.AddText(new Vector2(textX, y), ImGui.GetColorU32(Theme.Accent), p.Romaji);
                y += ImGui.GetTextLineHeight() + 2f;
            }
        }
        using (Theme.TitleFont?.Push())
            draw.AddText(new Vector2(textX, y), ImGui.GetColorU32(showRomaji ? Theme.TextDim : Theme.Text), p.Role);

        ImGui.Dummy(new Vector2(width, Math.Max(bigSize.Y, 60f)));

        // What the particle does, drawn.
        DrawDiagram(p, width);

        using (textFont.Available ? textFont.Push() : null)
        {
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width);
            ImGui.TextWrapped(p.Explanation);
            ImGui.PopTextWrapPos();
            ImGui.Dummy(new Vector2(0f, 6f));
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.TextDim);
            ImGui.TextUnformatted("EXAMPLES");
            ImGui.PopStyleColor();
        }

        for (var i = 0; i < p.Examples.Length; i++)
            DrawExample(p.Examples[i], i, width);
    }

    // The particle's drawing (Pictures/particles/<romaji>.png): a whole picture sentence drawn by
    // hand, shown as it is, fitted to the width. Until it exists, a dashed box names the file.
    private const float DrawingMaxHeight = 190f;

    private void DrawDiagram(Particle p, float width)
    {
        var draw = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var wrap = Drawing(p.PictureFile);

        if (wrap == null)
        {
            const float height = 90f;
            var color = ImGui.GetColorU32(Theme.TextDim with { W = 0.5f });
            var end = start + new Vector2(width, height);
            for (var x = start.X; x < end.X; x += 10f)
            {
                draw.AddLine(new Vector2(x, start.Y), new Vector2(Math.Min(x + 5f, end.X), start.Y), color);
                draw.AddLine(new Vector2(x, end.Y), new Vector2(Math.Min(x + 5f, end.X), end.Y), color);
            }
            for (var y = start.Y; y < end.Y; y += 10f)
            {
                draw.AddLine(new Vector2(start.X, y), new Vector2(start.X, Math.Min(y + 5f, end.Y)), color);
                draw.AddLine(new Vector2(end.X, y), new Vector2(end.X, Math.Min(y + 5f, end.Y)), color);
            }
            var text = "Pictures/particles/" + p.PictureFile;
            var size = ImGui.CalcTextSize(text);
            draw.AddText(start + (new Vector2(width, height) - size) / 2f, ImGui.GetColorU32(Theme.TextDim), text);
            ImGui.Dummy(new Vector2(width, height + 8f));
            return;
        }

        var scale = Math.Min(width / wrap.Width, DrawingMaxHeight / wrap.Height);
        var drawn = new Vector2(wrap.Width, wrap.Height) * scale;
        var min = start + new Vector2((width - drawn.X) / 2f, 0f);
        draw.AddImage(wrap.Handle, min, min + drawn);
        ImGui.Dummy(new Vector2(width, drawn.Y + 8f));
    }

    // Where each drawing was found, or when it was last found missing (looked for again after a
    // couple of seconds, so a drawing added while the game runs shows up without a reload).
    private static readonly Dictionary<string, (string? Path, long CheckedAt)> DrawingPaths = new();

    private static IDalamudTextureWrap? Drawing(string file)
    {
        var now = Environment.TickCount64;
        if (!DrawingPaths.TryGetValue(file, out var found) || (found.Path == null && now - found.CheckedAt > 2000))
        {
            var dir = Plugin.PluginInterface.AssemblyLocation.Directory?.FullName ?? string.Empty;
            var path = Path.Combine(dir, "Pictures", "particles", file);
            found = (File.Exists(path) ? path : null, now);
            DrawingPaths[file] = found;
        }
        return found.Path == null ? null : Plugin.TextureProvider.GetFromFile(found.Path).GetWrapOrDefault();
    }

    // An example in a box: the sentence with the particle in gold, the sentence split into its
    // pieces (each with its romaji, particles outlined, this one filled), and the English.
    private void DrawExample(ParticleExample example, int index, float width)
    {
        var draw = ImGui.GetWindowDrawList();
        const float pad = 12f;
        draw.ChannelsSplit(2);
        draw.ChannelsSetCurrent(1);
        var start = ImGui.GetCursorScreenPos();
        ImGui.SetCursorScreenPos(start + new Vector2(pad, pad));
        var inner = width - 2f * pad;

        using (wordFont.Available ? wordFont.Push() : null)
        {
            var first = true;
            foreach (var (text, marked) in Particles.Split(example.Text))
            {
                if (!first) ImGui.SameLine(0f, 0f);
                ImGui.TextColored(marked ? Theme.Accent : Theme.Text, text);
                first = false;
            }
        }
        ImGui.SetCursorScreenPos(new Vector2(start.X + pad, ImGui.GetCursorScreenPos().Y + 4f));

        // The pieces, wrapping onto a new line when they run out of room.
        var pieces = example.Reading.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var rowStart = ImGui.GetCursorScreenPos();
        var x = rowStart.X;
        var y = rowStart.Y;
        var romajiHeight = showRomaji ? ImGui.GetTextLineHeight() + 2f : 0f;
        float chipHeight;
        using (textFont.Available ? textFont.Push() : null)
            chipHeight = ImGui.GetTextLineHeight() + 8f;

        foreach (var raw in pieces)
        {
            var marked = raw.StartsWith('[');
            var piece = raw.Trim('[', ']');
            var isParticle = marked || Particles.Set.Contains(piece);
            var romaji = Particles.Romanize(piece);

            Vector2 textSize;
            using (textFont.Available ? textFont.Push() : null)
                textSize = ImGui.CalcTextSize(piece);
            var romajiSize = showRomaji ? ImGui.CalcTextSize(romaji) : Vector2.Zero;
            var chipWidth = Math.Max(textSize.X, romajiSize.X) + 16f;

            if (x + chipWidth > rowStart.X + inner && x > rowStart.X)
            {
                x = rowStart.X;
                y += chipHeight + romajiHeight + 6f;
            }

            var min = new Vector2(x, y);
            var max = new Vector2(x + chipWidth, y + chipHeight);
            if (marked)
            {
                draw.AddRectFilled(min, max, ImGui.GetColorU32(Theme.Accent), 6f);
            }
            else
            {
                draw.AddRectFilled(min, max, ImGui.GetColorU32(Theme.CardBg), 6f);
                draw.AddRect(min, max, ImGui.GetColorU32(isParticle ? Theme.Accent with { W = 0.7f } : Theme.CardBorder), 6f, ImDrawFlags.None, 1f);
            }

            var color = marked ? Theme.AccentText : isParticle ? Theme.Accent : Theme.Text;
            using (textFont.Available ? textFont.Push() : null)
                draw.AddText(new Vector2(x + (chipWidth - textSize.X) / 2f, y + 4f), ImGui.GetColorU32(color), piece);
            if (showRomaji)
                draw.AddText(new Vector2(x + (chipWidth - romajiSize.X) / 2f, max.Y + 2f),
                    ImGui.GetColorU32(marked ? Theme.Accent : Theme.TextDim), romaji);

            x += chipWidth + 6f;
        }
        ImGui.SetCursorScreenPos(new Vector2(start.X + pad, y + chipHeight + romajiHeight + 6f));

        using (textFont.Available ? textFont.Push() : null)
        {
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + inner);
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.TextDim);
            ImGui.TextWrapped(example.English);
            ImGui.PopStyleColor();
            ImGui.PopTextWrapPos();
        }

        var end = new Vector2(start.X + width, ImGui.GetItemRectMax().Y + pad);
        draw.ChannelsSetCurrent(0);
        draw.AddRectFilled(start, end, ImGui.GetColorU32(Theme.Frame), 8f);
        draw.ChannelsMerge();
        ImGui.SetCursorScreenPos(new Vector2(start.X, end.Y + 8f));
        ImGui.Dummy(new Vector2(width, 0f));
    }

    private static void Line(float width)
    {
        var pos = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddLine(pos, pos + new Vector2(width, 0f), ImGui.GetColorU32(Theme.CardBorder), 1f);
        ImGui.Dummy(new Vector2(width, 6f));
    }
}
