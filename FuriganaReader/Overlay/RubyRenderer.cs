using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using FuriganaReader.Core;

namespace FuriganaReader.Overlay;

/// <summary>
/// Draws tokens as text with small furigana above each kanji word.
/// Call it inside an ImGui window or tooltip.
/// </summary>
internal static class RubyRenderer
{
    private readonly record struct Cell(
        string Text, string? Ruby, float Width, float TextWidth, float RubyWidth, float LeadGap);

    /// <param name="fontScale">Size of the main text compared to the default font.</param>
    /// <param name="rubyScale">Size of the furigana compared to the main text.</param>
    public static void Draw(Token[] tokens, float wrapWidth, float fontScale, float rubyScale)
    {
        ImGui.SetWindowFontScale(fontScale);

        var textH = ImGui.GetFontSize();
        var rubyH = textH * rubyScale;
        var rowH = rubyH + textH + textH * 0.15f;
        var spaceW = textH * 0.3f;

        // Step 1: split tokens into cells with measured widths.
        var cells = new List<Cell>(tokens.Length * 2);
        var lead = 0f;

        void Plain(string text)
        {
            if (text.Length == 0) return;
            var w = ImGui.CalcTextSize(text).X;
            cells.Add(new Cell(text, null, w, w, 0f, lead));
            lead = 0f;
        }

        foreach (var token in tokens)
        {
            if (token.SpaceBefore) lead = spaceW;

            if (token.Ruby == null)
            {
                Plain(token.Surface);
                continue;
            }

            Plain(token.Prefix);

            var textW = ImGui.CalcTextSize(token.Body).X;
            var rubyW = ImGui.CalcTextSize(token.Ruby).X * rubyScale;
            cells.Add(new Cell(token.Body, token.Ruby, Math.Max(textW, rubyW), textW, rubyW, lead));
            lead = 0f;

            Plain(token.Tail);
        }

        // Step 2: place cells left to right, wrapping to a new row when full.
        var origin = ImGui.GetCursorScreenPos();
        float x = 0f, y = 0f, usedWidth = 0f;

        foreach (var cell in cells)
        {
            var gap = x == 0f ? 0f : cell.LeadGap;
            if (x > 0f && x + gap + cell.Width > wrapWidth)
            {
                x = 0f;
                y += rowH;
                gap = 0f;
            }

            x += gap;
            var left = origin.X + x;
            var rowTop = origin.Y + y;

            if (cell.Ruby != null)
            {
                ImGui.SetWindowFontScale(fontScale * rubyScale);
                ImGui.SetCursorScreenPos(new Vector2(left + (cell.Width - cell.RubyWidth) / 2f, rowTop));
                ImGui.TextUnformatted(cell.Ruby);
                ImGui.SetWindowFontScale(fontScale);
            }

            ImGui.SetCursorScreenPos(new Vector2(left + (cell.Width - cell.TextWidth) / 2f, rowTop + rubyH));
            ImGui.TextUnformatted(cell.Text);

            x += cell.Width;
            usedWidth = Math.Max(usedWidth, x);
        }

        // Step 3: tell ImGui how much room we used, so the window sizes itself correctly.
        ImGui.SetCursorScreenPos(origin);
        ImGui.Dummy(new Vector2(Math.Max(usedWidth, 1f), y + rowH));

        ImGui.SetWindowFontScale(1f);
    }
}
