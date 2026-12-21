using System;
using System.Collections.Generic;
using Dalamud;
using Dalamud.Interface.ManagedFontAtlas;

namespace FuriganaReader.Windows;

/// <summary>
/// Noto Sans CJK fonts (shipped with Dalamud) for the plugin's windows. Each window keeps its own
/// atlas, built for only the characters it shows, so a font stays small and builds quickly.
/// </summary>
public static class JapaneseFonts
{
    /// <summary>Latin text with accents (gojūon) and dashes.</summary>
    public static readonly ushort[] Latin = [0x20, 0x7E, 0xA0, 0x17F, 0x2010, 0x2027];

    /// <summary>Latin text and Japanese punctuation (、。「」).</summary>
    public static readonly ushort[] LatinAndPunctuation = [.. Latin, 0x3000, 0x303F];

    /// <summary>Kana only, for fonts that show nothing else (kana tiles, large kana).</summary>
    public static readonly ushort[] KanaOnly = [0x3041, 0x30FC, 0];

    public static IFontAtlas NewAtlas(string name) =>
        Plugin.PluginInterface.UiBuilder.CreateFontAtlas(FontAtlasAutoRebuildMode.Async, true, name);

    public static IFontHandle Noto(IFontAtlas atlas, float sizePx, ushort[] ranges) =>
        atlas.NewDelegateFontHandle(e =>
            e.OnPreBuild(tk => tk.AddDalamudAssetFont(
                DalamudAsset.NotoSansCjkMedium,
                new SafeFontConfig { SizePx = sizePx, GlyphRanges = ranges })));

    /// <summary>
    /// Noto for text, with the radicals font (Data/JapaneseRadicals.otf, from Kanji alive) merged in
    /// for the radicals: it draws the variants Unicode has no character for, in the same design.
    /// </summary>
    public static IFontHandle NotoWithRadicals(IFontAtlas atlas, float sizePx, ushort[] textRanges, ushort[] radicalRanges) =>
        atlas.NewDelegateFontHandle(e =>
            e.OnPreBuild(tk =>
            {
                var font = tk.AddDalamudAssetFont(
                    DalamudAsset.NotoSansCjkMedium,
                    new SafeFontConfig { SizePx = sizePx, GlyphRanges = textRanges });
                tk.AddFontFromFile(
                    Core.DataFiles.PathOf("JapaneseRadicals.otf"),
                    new SafeFontConfig { SizePx = sizePx, GlyphRanges = radicalRanges, MergeFont = font });
            }));

    /// <summary>The radicals font alone, for the given characters.</summary>
    public static IFontHandle Radicals(IFontAtlas atlas, float sizePx, ushort[] ranges) =>
        atlas.NewDelegateFontHandle(e =>
            e.OnPreBuild(tk => tk.AddFontFromFile(
                Core.DataFiles.PathOf("JapaneseRadicals.otf"),
                new SafeFontConfig { SizePx = sizePx, GlyphRanges = ranges })));

    /// <summary>
    /// ImGui glyph ranges (pairs, ending in 0): the given blocks (pairs) and then each character
    /// that is not in them.
    /// </summary>
    public static ushort[] Ranges(ushort[] blocks, IEnumerable<char> chars)
    {
        var ranges = new List<ushort>(blocks);
        var seen = new HashSet<char>();
        foreach (var ch in chars)
        {
            if (!seen.Add(ch) || InBlocks(blocks, ch)) continue;
            ranges.Add(ch);
            ranges.Add(ch);
        }
        ranges.Add(0);
        return ranges.ToArray();
    }

    private static bool InBlocks(ushort[] blocks, char ch)
    {
        for (var i = 0; i + 1 < blocks.Length; i += 2)
            if (ch >= blocks[i] && ch <= blocks[i + 1]) return true;
        return false;
    }

    /// <summary>Pushes the font if it has been built, else nothing (text falls back to the default font).</summary>
    public static IDisposable? PushIfReady(this IFontHandle? font) => font is { Available: true } ? font.Push() : null;
}
