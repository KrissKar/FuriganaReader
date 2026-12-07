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

/// <summary>Word meanings on hover: finding the word under the mouse and drawing the meaning box.</summary>
public sealed unsafe partial class FuriganaOverlay
{
    // Word meanings on hover: the words of each text, the word under the mouse this frame, and the
    // game font the meaning box is written in.
    private readonly record struct WordSpan(int Start, int Length, string Surface, string? Lemma, string? Reading);

    private readonly record struct HoverWord(
        string Surface, string? Lemma, string? Reading, Vector2 Min, Vector2 Max, float RubyAbove, int StackKey);

    private readonly ConditionalWeakTable<Token[], WordSpan[]> wordCache = new();
    private readonly ConditionalWeakTable<Token[], bool[]> boundaryCache = new();

    // The word found for the last hovered character, so the search runs once per character.
    private Token[]? lastHoverTokens;
    private int lastHoverIndex = -1;
    private WordSpan? lastHoverWord;

    // Longest compound tried around the hovered character, in characters.
    private const int MaxCompound = 10;

    // If the mouse is over a kanji word of this text, remember the word and where it is on screen.
    // Of several windows under the mouse, the one in front wins.
    private void FindHoveredWord(
        Token[] tokens, string text, TextLayout layout, Vector2 scale, float top, float pitchPx, int horizontal,
        Vector2 nodePos, float nodeW, float nodeH, bool hasClip, Vector2 clipMin, Vector2 clipMax,
        float glyphInsetPx, float emPx, float rubyAbove)
    {
        var blockBottom = top + layout.LineCount * pitchPx;
        if (mouse.X < nodePos.X || mouse.X > nodePos.X + nodeW) return;
        if (mouse.Y < Math.Min(nodePos.Y, top) || mouse.Y > Math.Max(nodePos.Y + nodeH, blockBottom)) return;
        if (hasClip && (mouse.X < clipMin.X || mouse.X > clipMax.X || mouse.Y < clipMin.Y || mouse.Y > clipMax.Y)) return;
        if (haveHover && !IsKeyInFront(currentStackKey, hovered.StackKey)) return;

        float LineLeft(int ln)
        {
            var lw = layout.LineWidth[ln] * scale.X;
            return horizontal == 1 ? nodePos.X + (nodeW - lw) / 2f
                : horizontal == 2 ? nodePos.X + nodeW - lw
                : nodePos.X;
        }

        // The character under the mouse.
        var n = Math.Min(text.Length, layout.X.Length);
        var hit = -1;
        for (var i = 0; i < n; i++)
        {
            if (text[i] == '\n') continue;

            var ln = layout.Line[i];
            var x0 = LineLeft(ln) + layout.X[i] * scale.X;
            var x1 = x0 + layout.Adv[i] * scale.X;
            var y0 = top + ln * pitchPx;
            if (mouse.X >= x0 && mouse.X < x1 && mouse.Y >= y0 && mouse.Y < y0 + pitchPx)
            {
                hit = i;
                break;
            }
        }

        if (hit < 0) return;

        WordSpan? found;
        if (ReferenceEquals(tokens, lastHoverTokens) && hit == lastHoverIndex)
        {
            found = lastHoverWord;
        }
        else
        {
            found = PickWord(tokens, text, layout, hit);
            lastHoverTokens = tokens;
            lastHoverIndex = hit;
            lastHoverWord = found;
        }

        if (found is { } w)
        {
            // The part of the word on the hovered line.
            // The word's characters on the hovered line (not the whole line box, which includes line spacing).
            var line = layout.Line[hit];
            var glyphTop = top + line * pitchPx + glyphInsetPx;
            var min = new Vector2(float.MaxValue, glyphTop);
            var max = new Vector2(float.MinValue, glyphTop + emPx);
            for (var i = w.Start; i < w.Start + w.Length && i < n; i++)
            {
                if (layout.Line[i] != line) continue;
                var x0 = LineLeft(line) + layout.X[i] * scale.X;
                min.X = Math.Min(min.X, x0);
                max.X = Math.Max(max.X, x0 + layout.Adv[i] * scale.X);
            }

            hovered = new HoverWord(w.Surface, w.Lemma, w.Reading, min, max, rubyAbove, currentStackKey);
            haveHover = true;
        }
    }

    // The word to explain for the hovered character. The tokenizer splits compounds into small pieces
    // (特殊陸戦隊 -> 特殊 / 陸戦 / 隊), so the longest run of neighbouring pieces around the character that
    // is a dictionary entry wins (陸戦隊, "marines"). The tokenizer's own word is kept when it is at least
    // as long, because it knows the dictionary form of conjugated words (受けた -> 受ける).
    private WordSpan? PickWord(Token[] tokens, string text, TextLayout layout, int hit)
    {
        if (!wordCache.TryGetValue(tokens, out var words))
        {
            words = BuildWords(tokens, text);
            wordCache.Add(tokens, words);
        }

        WordSpan? own = null;
        foreach (var w in words)
        {
            if (hit >= w.Start && hit < w.Start + w.Length)
            {
                own = w;
                break;
            }
        }

        if (!boundaryCache.TryGetValue(tokens, out var bounds))
        {
            bounds = BuildBoundaries(tokens, text);
            boundaryCache.Add(tokens, bounds);
        }

        bool IsWordChar(int i) =>
            i >= 0 && i < text.Length && (TextUtil.IsKanji(text[i]) || TextUtil.IsKana(text[i])) &&
            (i >= layout.Line.Length || layout.Line[i] == layout.Line[hit]);

        var bestStart = -1;
        var bestEnd = -1;
        if (IsWordChar(hit))
        {
            for (var start = hit; start >= 0 && hit - start < MaxCompound && IsWordChar(start); start--)
            {
                if (!bounds[start]) continue;

                var maxEnd = Math.Min(text.Length, start + MaxCompound);
                var end = hit + 1;
                while (end < maxEnd && IsWordChar(end)) end++;

                for (; end > hit; end--)
                {
                    if (!bounds[end] || end - start <= bestEnd - bestStart) continue;

                    var candidate = text[start..end];
                    if (!TextUtil.HasKanji(candidate) || !IsKnownWord(candidate)) continue;

                    bestStart = start;
                    bestEnd = end;
                    break;
                }
            }
        }

        var ownKnown = own is { } o && FindMeaning(o.Lemma, o.Surface, o.Reading) != null;
        if (bestStart < 0 || (ownKnown && own!.Value.Length >= bestEnd - bestStart))
            return own;

        var compound = text[bestStart..bestEnd];
        return new WordSpan(bestStart, bestEnd - bestStart, compound, compound, null);
    }

    // A word the meaning box can explain: one with a meaning in My Dictionary (or the shipped
    // glossary), or one the dictionary has.
    private bool IsKnownWord(string text) =>
        furigana.Overrides.GetMeaning(text, out _) != null || meanings.Contains(text);

    // The meaning to show: one written in My Dictionary (or the shipped glossary) first, then the dictionary.
    private Meaning? FindMeaning(string? lemma, string surface, string? reading)
    {
        foreach (var form in new[] { lemma, surface })
        {
            var own = furigana.Overrides.GetMeaning(form, out var fromUser);
            if (own == null) continue;

            var senses = own.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (senses.Length > 0) return new Meaning(senses, fromUser ? "My Dictionary" : "Furigana Reader");
        }

        return meanings.Lookup(lemma, surface, reading);
    }

    // Positions in the text where a token starts or ends.
    private static bool[] BuildBoundaries(Token[] tokens, string text)
    {
        var bounds = new bool[text.Length + 1];
        bounds[0] = true;
        bounds[text.Length] = true;

        var pos = 0;
        foreach (var t in tokens)
        {
            var surface = t.Surface;
            if (surface.Length == 0) continue;

            var start = text.IndexOf(surface, pos, StringComparison.Ordinal);
            if (start < 0) continue;
            pos = start + surface.Length;

            bounds[start] = true;
            bounds[pos] = true;
        }

        return bounds;
    }

    // A higher layer is in front; inside a layer the lower draw order is in front (see IsInFront).
    private static bool IsKeyInFront(int a, int b)
    {
        var layerA = a >> 16;
        var layerB = b >> 16;
        if (layerA != layerB) return layerA > layerB;
        return (a & 0xFFFF) < (b & 0xFFFF);
    }

    // The words of a text that contain kanji, with where they start. Parts of one word (split at its
    // inner kana) are joined back together.
    private static WordSpan[] BuildWords(Token[] tokens, string text)
    {
        var list = new List<WordSpan>();
        var pos = 0;
        var groupStart = -1;
        var groupEnd = -1;
        var group = int.MinValue;
        Token? first = null;

        void Flush()
        {
            if (first == null || groupStart < 0) return;
            var surface = text[groupStart..groupEnd];
            if (TextUtil.HasKanji(surface))
                list.Add(new WordSpan(groupStart, groupEnd - groupStart, surface, first.Lemma, first.WordReading));
        }

        foreach (var t in tokens)
        {
            var surface = t.Surface;
            if (surface.Length == 0) continue;

            var start = text.IndexOf(surface, pos, StringComparison.Ordinal);
            if (start < 0) continue;
            pos = start + surface.Length;

            if (first != null && t.Group >= 0 && t.Group == group)
            {
                groupEnd = pos;
                continue;
            }

            Flush();
            first = t;
            group = t.Group;
            groupStart = start;
            groupEnd = pos;
        }

        Flush();
        return list.ToArray();
    }

    // The game's own artwork for the meaning box: the area name banner (window _AreaText).
    // A 108x40 pill (in normal-resolution units) that stretches sideways, with 24-unit rounded caps.
    private const string BannerTexture = "ui/uld/ScreenInfo_hr1.tex";
    private const float BannerU = 108f, BannerV = 88f, BannerW = 108f, BannerH = 40f, BannerCap = 24f;
    private const float HighRes = 2f; // _hr1 textures are drawn at twice the resolution of their part numbers

    // Text colours of that banner: warm white (the game adds a golden-brown outline, left out here
    // because it makes small text harder to read).
    private static readonly uint BannerText = Pack(0xEE, 0xE1, 0xC5, 0xFF);
    private static readonly uint BannerNote = Pack(0xB8, 0xAE, 0x98, 0xFF);

    // The simple box: dark, rounded, thin warm border, warm white text without an outline.
    private static readonly uint SimpleFill = Pack(28, 28, 28, 237);
    private static readonly uint SimpleBorder = Pack(107, 102, 92, 217);
    private static readonly uint SimpleText = Pack(247, 235, 204, 255);
    private static readonly uint SimpleNote = Pack(165, 158, 140, 255);

    // The meaning box: the game's area name banner, with the meanings in its font and colours, just
    // above the word's reading (below the word when there is no room above).
    private void DrawMeaning(Vector2 viewport)
    {
        if (!haveHover) return;
        var h = hovered;
        haveHover = false;

        var center = (h.Min + h.Max) / 2f;
        if (IsPointCovered(center, h.StackKey, viewport)) return;

        var meaning = FindMeaning(h.Lemma, h.Surface, h.Reading);
        if (meaning == null || meaning.Senses.Length == 0) return;
        var senses = meaning.Senses;

        IDisposable? pushed = meaningFont.Available ? meaningFont.Push() : null;
        try
        {
            var font = ImGui.GetFont();
            var fontPx = ImGui.GetFontSize();

            // Compact: a single line is the text plus a few pixels above and below, and the artwork is
            // scaled down to that height (its caps shrink with it).
            var ui = ImGuiHelpers.GlobalScale;
            var unit = (fontPx + 12f * ui) / BannerH;

            // Lines of text, wrapped to a comfortable width.
            var maxWidth = 320f * ui;
            var lines = new List<(string Text, uint Color)>();
            var simple = config.MeaningBoxStyle == 1;
            for (var k = 0; k < senses.Length; k++)
                Wrap(senses.Length > 1 ? $"{k + 1}. {senses[k]}" : senses[k], maxWidth, simple ? SimpleText : BannerText, lines);
            if (meaning.Source != "JMdict")
                lines.Add((meaning.Source, simple ? SimpleNote : BannerNote)); // Wiktionary is edited more loosely, so say so

            var textWidth = 0f;
            foreach (var (text, _) in lines) textWidth = Math.Max(textWidth, ImGui.CalcTextSize(text).X);

            var lineHeight = fontPx * 1.15f;
            var cap = simple ? 12f * ui : BannerCap * unit; // space left and right of the text
            var boxHeight = Math.Max(BannerH * unit, lines.Count * lineHeight + 12f * ui);
            var size = new Vector2(textWidth + cap * 2f, boxHeight);

            // Place it.
            // Right on top of the word's reading, or just below the word when there is no room above.
            var gap = 1f * ui;
            var top = h.Min.Y - h.RubyAbove - gap - size.Y;
            if (top < 4f) top = h.Max.Y + 3f * ui;
            var left = Math.Clamp(center.X - size.X / 2f, 4f, Math.Max(4f, viewport.X - size.X - 4f));
            var min = new Vector2(left, top);

            var drawList = ImGui.GetForegroundDrawList();
            if (simple)
            {
                var rounding = 10f * ui;
                drawList.AddRectFilled(min, min + size, SimpleFill, rounding);
                drawList.AddRect(min, min + size, SimpleBorder, rounding);
            }
            else
            {
                DrawBanner(drawList, min, size, unit);
            }

            // Text centred in the box, without an outline (it reads cleaner at this size).
            var y = min.Y + (size.Y - lines.Count * lineHeight) / 2f + (lineHeight - fontPx) / 2f;
            foreach (var (text, color) in lines)
            {
                var x = min.X + cap;
                var pos = new Vector2(x, y);

                drawList.AddText(font, fontPx, pos, color, text);
                y += lineHeight;
            }
        }
        finally
        {
            pushed?.Dispose();
        }
    }

    // The banner artwork stretched to the box: the rounded caps keep their size, the middle stretches.
    // For more than one line the box grows in height and the middle rows of the artwork stretch too.
    private static void DrawBanner(ImDrawListPtr drawList, Vector2 min, Vector2 size, float unit)
    {
        var wrap = Plugin.TextureProvider.GetFromGame(BannerTexture).GetWrapOrDefault();
        if (wrap == null)
        {
            // Artwork not loaded (yet): a plain box in the banner's colours.
            drawList.AddRectFilled(min, min + size, Pack(30, 28, 26, 235), size.Y / 2f);
            return;
        }

        var tw = (float)wrap.Width;
        var th = (float)wrap.Height;

        float[] xs = { min.X, min.X + BannerCap * unit, min.X + size.X - BannerCap * unit, min.X + size.X };
        float[] us =
        {
            BannerU * HighRes / tw, (BannerU + BannerCap) * HighRes / tw,
            (BannerU + BannerW - BannerCap) * HighRes / tw, (BannerU + BannerW) * HighRes / tw,
        };

        // Rows: one when the box has the artwork's own height, three (top, stretched middle, bottom) when taller.
        var edge = BannerH / 2f - 4f; // keep the rounded top and bottom of the caps
        float[] ys, vs;
        if (size.Y <= BannerH * unit + 0.5f)
        {
            ys = new[] { min.Y, min.Y + size.Y };
            vs = new[] { BannerV * HighRes / th, (BannerV + BannerH) * HighRes / th };
        }
        else
        {
            ys = new[] { min.Y, min.Y + edge * unit, min.Y + size.Y - edge * unit, min.Y + size.Y };
            vs = new[]
            {
                BannerV * HighRes / th, (BannerV + edge) * HighRes / th,
                (BannerV + BannerH - edge) * HighRes / th, (BannerV + BannerH) * HighRes / th,
            };
        }

        for (var r = 0; r < ys.Length - 1; r++)
        for (var col = 0; col < 3; col++)
        {
            drawList.AddImage(wrap.Handle,
                new Vector2(xs[col], ys[r]), new Vector2(xs[col + 1], ys[r + 1]),
                new Vector2(us[col], vs[r]), new Vector2(us[col + 1], vs[r + 1]));
        }
    }

    // Splits text into lines no wider than maxWidth, breaking at spaces (in the current font).
    private static void Wrap(string text, float maxWidth, uint color, List<(string, uint)> lines)
    {
        var line = string.Empty;
        foreach (var word in text.Split(' '))
        {
            var candidate = line.Length == 0 ? word : line + " " + word;
            if (line.Length > 0 && ImGui.CalcTextSize(candidate).X > maxWidth)
            {
                lines.Add((line, color));
                line = "   " + word; // continuation lines are indented a little
            }
            else
            {
                line = candidate;
            }
        }

        if (line.Length > 0) lines.Add((line, color));
    }

    private bool IsPointCovered(Vector2 p, int stackKey, Vector2 viewport)
    {
        foreach (var w in windows)
        {
            if (!IsInFront(w, stackKey)) continue;
            if (p.X < w.Min.X || p.X > w.Max.X || p.Y < w.Min.Y || p.Y > w.Max.Y) continue;
            if (!IsUsableOccluder(w, viewport)) continue;
            return true;
        }

        return false;
    }
}
