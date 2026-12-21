using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;

namespace FuriganaReader.Windows;

/// <summary>
/// Text drawn at any pixel size from a large rasterized font (the Kanji List and Radicals windows
/// draw everything this way, so it stays sharp at any zoom).
/// </summary>
public static class ScaledText
{
    // Text in a font at any pixel size. Falls back to the current font while
    // the font is still being built.
    public static void DrawText(IFontHandle? handle, float px, Vector2 pos, uint color, string text)
    {
        using (handle is { Available: true } ? handle.Push() : null)
            ImGui.GetWindowDrawList().AddText(ImGui.GetFont(), px, pos, color, text);
    }

    // Where the ink of a character starts and ends, measured down from the top of its line, at px.
    public static unsafe (float Top, float Bottom) InkRows(IFontHandle? handle, float px, char c)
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

    public static Vector2 Measure(IFontHandle? handle, float px, string text)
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
