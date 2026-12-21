using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using FuriganaReader.Core;

namespace FuriganaReader.Windows;

/// <summary>
/// Find a kanji by its parts, without knowing its reading or meaning: every part, by stroke count;
/// clicking parts narrows the Kanji List to the kanji that have all of them. Parts that would leave
/// no kanji are dimmed. Drawn inside the Kanji List, on its left, opened with the 部 button.
/// </summary>
public sealed class PartsPanel : IDisposable
{
    private const float TileSize = 38f;
    private const float Gap = 4f;

    private readonly Plugin plugin;
    private readonly IFontAtlas atlas;
    private IFontHandle? headingFont;
    private IFontHandle? textFont;
    private IFontHandle? partFont;

    // The parts grouped by stroke count, worked out once the kanji data is there.
    private (int Strokes, string Label, KanjiPart[] Parts)[]? groups;
    private string countLabel = string.Empty;
    private int countedVersion = -1;

    public PartsPanel(Plugin plugin)
    {
        this.plugin = plugin;
        atlas = JapaneseFonts.NewAtlas("FuriganaParts");
    }

    public void Dispose() => atlas.Dispose();

    /// <summary>Draws the panel as a card of the given size at the cursor.</summary>
    public void Draw(Vector2 size)
    {
        Theme.PanelBegin("##kanjiparts", size, scroll: false, padding: new Vector2(14f, 12f));
        try
        {
            DrawContent();
        }
        finally
        {
            Theme.PanelEnd();
        }
    }

    private void DrawContent()
    {
        var data = plugin.Kanji;
        if (!data.Ready)
        {
            ImGui.TextColored(Theme.TextDim, data.Error != null ? $"Could not load the kanji list: {data.Error}" : "Loading...");
            return;
        }

        if (groups == null)
        {
            if (data.Parts.Count == 0)
            {
                ImGui.TextColored(Theme.TextDim, "The kanji parts could not be loaded.");
                return;
            }

            groups = data.Parts.GroupBy(p => p.Strokes)
                .Select(g => (g.Key, g.Key.ToString(), g.ToArray()))
                .ToArray();
            var ranges = JapaneseFonts.Ranges(JapaneseFonts.Latin, data.Parts.Select(p => p.Shown));
            headingFont = JapaneseFonts.Noto(atlas, 26f, JapaneseFonts.Ranges(JapaneseFonts.Latin, []));
            textFont = JapaneseFonts.Noto(atlas, 17f, ranges);
            partFont = JapaneseFonts.Noto(atlas, 25f, ranges);
        }

        var search = plugin.PartSearch;
        if (countedVersion != search.Version)
        {
            countLabel = search.Active ? $"{search.Matches.Count} kanji" : string.Empty;
            countedVersion = search.Version;
        }

        using (headingFont.PushIfReady())
            ImGui.TextUnformatted("Radicals");
        using (textFont.PushIfReady())
            DrawHeader(search);
        ImGui.Dummy(new Vector2(0f, 4f));

        using var child = Dalamud.Interface.Utility.Raii.ImRaii.Child("##kanjipartsgrid", ImGui.GetContentRegionAvail(), false);
        if (child.Success) DrawGrid(search);
    }

    // What to do, the chosen parts (click one to drop it), how many kanji are left, and Clear.
    private void DrawHeader(PartSearch search)
    {
        ImGui.TextColored(Theme.TextDim, "Click the parts you see in a kanji to narrow the list.");
        ImGui.Dummy(new Vector2(0f, 2f));

        if (!search.Active)
        {
            ImGui.TextColored(Theme.TextDim, "No parts chosen.");
            return;
        }

        KanjiPart? drop = null;
        foreach (var part in search.Chosen)
        {
            using (partFont.PushIfReady())
            {
                if (Tile(part, chosen: true, possible: true, size: 32f)) drop = part;
            }
            ImGui.SameLine(0f, Gap);
        }
        if (drop != null) search.Toggle(drop);

        var right = ImGui.GetWindowContentRegionMax().X;
        var clearWidth = ImGui.CalcTextSize("Clear").X + 24f;
        var countWidth = ImGui.CalcTextSize(countLabel).X;
        ImGui.SameLine(Math.Max(ImGui.GetCursorPosX(), right - clearWidth - countWidth - 12f));
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + (32f - ImGui.GetTextLineHeight()) / 2f);
        ImGui.TextColored(Theme.Accent, countLabel);
        ImGui.SameLine(right - clearWidth);
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() - (32f - ImGui.GetFrameHeight()) / 2f);
        if (Theme.Button("Clear")) search.Clear();
    }

    // Every part in one compact grid, like Jisho's: each stroke count starts with a gold number
    // tile in the flow, and rows wrap to the panel's width. Placed by hand, so rows sit exactly
    // one gap apart.
    private void DrawGrid(PartSearch search)
    {
        var origin = ImGui.GetCursorPos();
        var width = ImGui.GetContentRegionAvail().X;
        var step = TileSize + Gap;
        var x = 0f;
        var y = 0f;

        void Next()
        {
            if (x > 0f && x + TileSize > width)
            {
                x = 0f;
                y += step;
            }
            ImGui.SetCursorPos(origin + new Vector2(x, y));
        }

        using (partFont.PushIfReady())
        {
            foreach (var (_, label, parts) in groups!)
            {
                Next();
                StrokeLabel(label);
                x += step;
                foreach (var part in parts)
                {
                    Next();
                    if (Tile(part, search.IsChosen(part), search.IsPossible(part), TileSize))
                        search.Toggle(part);
                    x += step;
                }
            }
        }

        ImGui.SetCursorPos(origin + new Vector2(0f, y + step));
        ImGui.Dummy(new Vector2(1f, 0f));
    }

    // The stroke count before a group: a gold number on a dark gold tile.
    private void StrokeLabel(string label)
    {
        var pos = ImGui.GetCursorScreenPos();
        ImGui.Dummy(new Vector2(TileSize));
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(pos, pos + new Vector2(TileSize), ImGui.GetColorU32(Theme.AccentDark), 5f);
        using (textFont.PushIfReady())
        {
            var size = ImGui.CalcTextSize(label);
            draw.AddText(pos + (new Vector2(TileSize) - size) / 2f, ImGui.GetColorU32(Theme.Accent), label);
        }
    }

    // A part: gold when chosen, dimmed (and not clickable) when it would leave no kanji. Its
    // meaning shows on hover.
    private bool Tile(KanjiPart part, bool chosen, bool possible, float size)
    {
        var pos = ImGui.GetCursorScreenPos();
        ImGui.PushID(part.Index);
        var clicked = ImGui.InvisibleButton("##part", new Vector2(size)) && (possible || chosen);
        ImGui.PopID();
        var hovered = ImGui.IsItemHovered();

        var draw = ImGui.GetWindowDrawList();
        var fill = chosen ? Theme.Accent : hovered && possible ? Theme.FrameHover : Theme.Frame;
        draw.AddRectFilled(pos, pos + new Vector2(size), ImGui.GetColorU32(fill), 6f);
        var color = chosen ? Theme.AccentText : possible ? Theme.Text : Theme.TextDim with { W = 0.35f };
        var textSize = ImGui.CalcTextSize(part.Text);
        draw.AddText(pos + (new Vector2(size) - textSize) / 2f, ImGui.GetColorU32(color), part.Text);

        if (hovered)
        {
            using (textFont.PushIfReady())
                ImGui.SetTooltip(possible || chosen ? part.Meaning : $"{part.Meaning} (no kanji has this with the parts chosen)");
            if (possible || chosen) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        return clicked;
    }
}
