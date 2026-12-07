using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.GameFonts;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.FFXIV.Component.GUI;
using FuriganaReader.Core;

namespace FuriganaReader.Overlay;

/// <summary>Measuring where each character of a text sits, using the game's own text layout.</summary>
public sealed unsafe partial class FuriganaOverlay
{
    // Asks the game how wide each character is, using the node's own font. Lines break where the
    // game breaks them: on new lines, and where its own layout wraps the text.
    private TextLayout BuildLayout(AtkTextNode* tn, string text, byte px, float scaleX)
    {
        var n = text.Length;
        var layout = new TextLayout(n);

        // A full-width character gives the size of one "em" and the height of a single line.
        Measure(tn, "国", 0, 1, out var emW, out var emH);
        var em = emW > 0 ? (float)emW : Math.Max(1f, (float)tn->FontSize);
        var oneLine = emH > 0 ? (float)emH : em;
        layout.Em = em;
        layout.OneLine = oneLine;

        var lineWidths = new List<float>();
        var lineStart = 0;
        var line = 0;
        var prev = 0f; // width of the current line so far

        for (var i = 0; i < n; i++)
        {
            var c = text[i];
            if (c == '\n')
            {
                layout.X[i] = prev;
                layout.Adv[i] = 0f;
                layout.Line[i] = line;
                lineWidths.Add(prev);
                line++;
                lineStart = i + 1;
                prev = 0f;
                continue;
            }

            // Width of the line from its start up to and including this character.
            Measure(tn, text, lineStart, i - lineStart + 1, out var w, out var h);
            float width = w;

            // If the measured text got taller than one line, the game wrapped it: start a new line here.
            if (i > lineStart && h > oneLine * 1.4f && NoBreakBefore.IndexOf(c) < 0)
            {
                lineWidths.Add(prev);
                line++;
                lineStart = i;
                prev = 0f;

                Measure(tn, text, i, 1, out w, out h);
                width = w;
            }

            layout.X[i] = prev;
            layout.Adv[i] = Math.Max(0f, width - prev);
            layout.Line[i] = line;
            prev = width;
        }

        lineWidths.Add(prev);
        layout.LineWidth = lineWidths.ToArray();
        layout.LineCount = lineWidths.Count;

        // Height of the whole block as the game draws it (all lines, including line spacing).
        ushort bw = 0;
        ushort bh = 0;
        tn->GetTextDrawSize(&bw, &bh);
        layout.BlockHeight = bh;

        // Re-measure at the size the game really draws at (see ProcessText).
        if (scaleX > 0.01f)
            RemeasureAtPixelSize(tn, text, layout, px, scaleX);

        ApplyHiddenLead(tn, layout, bw);

        if (config.LogMeasurements)
        {
            try
            {
                LogLayout(tn, text, layout, bw, bh, px, scaleX);
            }
            catch (Exception ex)
            {
                Plugin.Log.Error(ex, "[Furigana] measurement logging failed");
            }
        }

        return layout;
    }

    // Some texts start with something the cleaned text does not have: spaces the game uses to indent
    // (menus like the aetheryte list leave room for a star icon), or an icon code. The game measures
    // the real text, so on a single line the difference between its width and ours is that lead-in,
    // and every character moves right by it.
    private static void ApplyHiddenLead(AtkTextNode* tn, TextLayout layout, ushort realWidth)
    {
        if (layout.LineCount != 1 || realWidth == 0 || layout.LineWidth.Length == 0) return;

        var raw = tn->NodeText.AsSpan();
        if (raw.Length == 0) return;

        // Only when the real text starts with a space (ASCII or full-width) or a code: then the extra
        // width is at the front. Anything else is left alone.
        var startsHidden = raw[0] == 0x20 || raw[0] == 0x02 ||
                           (raw.Length >= 3 && raw[0] == 0xE3 && raw[1] == 0x80 && raw[2] == 0x80);
        if (!startsHidden) return;

        var lead = realWidth - layout.LineWidth[0];
        if (lead < layout.Em * 0.2f || lead >= realWidth) return;

        for (var i = 0; i < layout.X.Length; i++)
            layout.X[i] += lead;
        layout.LineWidth[0] = realWidth;
    }

    // Measures every character again with the font temporarily set to the on-screen pixel size and the
    // node temporarily very wide (so the game does not wrap while measuring). Line breaks stay as the
    // first pass found them. Results are stored in the node's own units (pixels divided by scale), so the
    // rest of the code can keep multiplying by the scale.
    private void RemeasureAtPixelSize(AtkTextNode* tn, string text, TextLayout layout, byte px, float scaleX)
    {
        var node = (AtkResNode*)tn;
        var oldFont = tn->FontSize;
        var oldWidth = node->Width;
        var oldSpacing = tn->CharSpacing;

        // Whole-pixel glyph widths are rounded, and the rounding adds up along a line. Measuring at a much
        // larger size and dividing back down gives the widths without that rounding.
        // The exact drawn size is font size times scale (for example 16.2, not 16), so the big size is
        // chosen to be that exact size times a whole-number-free factor.
        var target = tn->FontSize * scaleX;
        var unrounded = target >= 1f;
        var f = unrounded ? 255f / target : 1f;
        var d = scaleX * f;

        try
        {
            tn->FontSize = unrounded ? (byte)255 : px;
            tn->CharSpacing = (byte)(sbyte)Math.Clamp((int)Math.Round((sbyte)oldSpacing * (double)f), -128, 127);
            node->Width = ushort.MaxValue;

            Measure(tn, "国", 0, 1, out var emW, out _);
            if (emW > 0) layout.Em = emW / d;

            var line = -1;
            var lineStart = 0;
            var prev = 0f;

            for (var i = 0; i < text.Length; i++)
            {
                if (text[i] == '\n') continue;

                if (layout.Line[i] != line)
                {
                    if (line >= 0) layout.LineWidth[line] = prev / d;
                    line = layout.Line[i];
                    lineStart = i;
                    prev = 0f;
                }

                Measure(tn, text, lineStart, i - lineStart + 1, out var w, out _);
                layout.X[i] = prev / d;
                layout.Adv[i] = Math.Max(0f, (w - prev) / d);
                prev = w;
            }

            if (line >= 0) layout.LineWidth[line] = prev / d;
        }
        finally
        {
            tn->FontSize = oldFont;
            tn->CharSpacing = oldSpacing;
            node->Width = oldWidth;
        }
    }

    // Debug: writes how the game measured this text to the Dalamud log (/xllog), so measuring can be
    // compared with what is actually drawn. Each character shows its width measured alone (single)
    // and the width it adds to the running line (prefix).
    private void LogLayout(AtkTextNode* tn, string text, TextLayout layout, ushort blockW, ushort blockH, byte px, float scaleX)
    {
        var sb = new StringBuilder();
        sb.Append($"[Furigana] measure {currentAddon} font={tn->FontSize} type={tn->AlignmentFontType >> 4} ");
        sb.Append($"scale={scaleX:0.###} px={px} charSp={tn->CharSpacing} nodeW={((AtkResNode*)tn)->Width} block={blockW}x{blockH} ");
        sb.Append($"lines=[{string.Join(",", layout.LineWidth)}] text={text.Replace('\n', '|')}\n");

        for (var i = 0; i < text.Length && i < 120; i++)
        {
            if (text[i] == '\n') continue;
            Measure(tn, text, i, 1, out var single, out _);
            sb.Append($"  {text[i]} single={single} prefix={layout.Adv[i]:0.#}\n");
        }

        Plugin.Log.Information("{Message}", sb.ToString());
    }

    // Measures a piece of text with this node's font settings.
    private void Measure(AtkTextNode* tn, string text, int start, int count, out ushort width, out ushort height)
    {
        var max = Encoding.UTF8.GetMaxByteCount(count) + 1;
        if (utf8.Length < max) utf8 = new byte[Math.Max(max, utf8.Length * 2)];

        var length = Encoding.UTF8.GetBytes(text, start, count, utf8, 0);
        utf8[length] = 0;

        ushort w = 0;
        ushort h = 0;
        fixed (byte* p = utf8)
        {
            tn->GetTextDrawSize(&w, &h, p);
        }

        width = w;
        height = h;
    }
}
