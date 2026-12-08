using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Textures.TextureWraps;

namespace FuriganaReader.Native;

/// <summary>
/// Makes a texture of one large kanji for the native Kanji List window. The game's own fonts are
/// bitmaps that stop at about 36 px, so a big kanji drawn with them is blurry. Instead the kanji is
/// rendered with Noto Sans CJK (shipped with Dalamud) into a texture once, and the window shows
/// that texture in an image node.
///
/// Rendering needs an ImGui frame, so requests are handled from UiBuilder.Draw.
/// </summary>
public sealed class BigKanjiTextures : IDisposable
{
    /// <summary>Texture size in pixels: twice the size shown at 100%, so it stays sharp up to 200%.</summary>
    public const float TexturePx = 280f;

    private const int CacheSize = 16;

    // A font per kanji, each in its own atlas so building one never disturbs another.
    private readonly Dictionary<char, (IFontAtlas Atlas, IFontHandle Font)> fonts = new();
    private readonly List<char> order = new();

    private char pending;
    private Action<IDalamudTextureWrap>? onReady;

    /// <summary>Starts building the font for a kanji, so a later Request is fast (e.g. on hover).</summary>
    public void Prepare(char kanji)
    {
        if (fonts.ContainsKey(kanji))
        {
            order.Remove(kanji);
            order.Add(kanji);
            return;
        }

        var atlas = Plugin.PluginInterface.UiBuilder.CreateFontAtlas(
            FontAtlasAutoRebuildMode.Async, false, $"FuriganaBigKanji{(int)kanji:X}");
        var ranges = new ushort[] { kanji, kanji, 0 };
        var font = atlas.NewDelegateFontHandle(e => e.OnPreBuild(tk => tk.AddDalamudAssetFont(
            DalamudAsset.NotoSansCjkMedium,
            new SafeFontConfig { SizePx = TexturePx, GlyphRanges = ranges })));

        fonts[kanji] = (atlas, font);
        order.Add(kanji);

        while (order.Count > CacheSize)
        {
            var oldest = order[0];
            if (oldest == pending) break;
            order.RemoveAt(0);
            fonts[oldest].Font.Dispose();
            fonts[oldest].Atlas.Dispose();
            fonts.Remove(oldest);
        }
    }

    /// <summary>
    /// Asks for a texture of this kanji. The callback runs on the game's main thread once it is
    /// rendered (usually the same or the next frame). A newer request replaces an unfinished one.
    /// The receiver owns the texture and disposes it.
    /// </summary>
    public void Request(char kanji, Action<IDalamudTextureWrap> callback)
    {
        Prepare(kanji);
        pending = kanji;
        onReady = callback;
    }

    /// <summary>Called from UiBuilder.Draw.</summary>
    public void Draw()
    {
        // An error here must not break the rest of the plugin's drawing; the kanji just stays blank.
        try
        {
            Render();
        }
        catch (Exception ex)
        {
            pending = '\0';
            onReady = null;
            Plugin.Log.Error(ex, "[Furigana] could not render a big kanji");
        }
    }

    private unsafe void Render()
    {
        if (pending == '\0' || onReady == null) return;
        if (!fonts.TryGetValue(pending, out var entry) || !entry.Font.Available) return;

        var kanji = pending;
        var callback = onReady;
        pending = '\0';
        onReady = null;

        var wrap = Plugin.TextureProvider.CreateDrawListTexture($"FuriganaBigKanji{(int)kanji:X}");
        wrap.Size = new Vector2(TexturePx);

        // Drawn far off screen into the background list (so nothing shows), then copied into the
        // texture with that corner as its top left.
        var drawList = ImGui.GetBackgroundDrawList();
        var origin = new Vector2(-9000f, -9000f);

        using (entry.Font.Push())
        {
            var font = ImGui.GetFont();
            var size = font.FontSize;
            var text = kanji.ToString();

            // Centre the ink of the glyph, not its line box.
            var glyph = font.FindGlyph(kanji);
            var inkCenter = glyph != null
                ? new Vector2((glyph->X0 + glyph->X1) / 2f, (glyph->Y0 + glyph->Y1) / 2f)
                : new Vector2(size / 2f);

            drawList.PushClipRect(origin, origin + new Vector2(TexturePx), false);
            drawList.AddText(font, size, origin + new Vector2(TexturePx / 2f) - inkCenter, 0xFFFFFFFF, text);
            drawList.PopClipRect();
        }

        wrap.Draw(drawList, origin, Vector2.One);
        callback(wrap);
    }

    public void Dispose()
    {
        foreach (var (atlas, font) in fonts.Values)
        {
            font.Dispose();
            atlas.Dispose();
        }

        fonts.Clear();
        order.Clear();
    }
}
