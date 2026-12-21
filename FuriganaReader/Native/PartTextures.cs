using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Textures.TextureWraps;
using FuriganaReader.Windows;

namespace FuriganaReader.Native;

/// <summary>
/// Small textures of kanji parts (亻, 氵, 艹) for the native Kanji List window, whose game fonts
/// lack many of them. Like <see cref="BigKanjiTextures"/>, each part is drawn with Noto Sans CJK
/// into a texture; one font holds every part. Requests are queued and rendered in batches from
/// UiBuilder.Draw, so a whole grid of parts is ready within a few frames. The receiver owns each texture.
/// </summary>
public sealed class PartTextures : IDisposable
{
    /// <summary>Texture size in pixels: about twice the size shown, so parts stay sharp when scaled up.</summary>
    public const float TexturePx = 72f;

    // Parts rendered per frame. Each is drawn at its own spot far off screen, so they don't overlap.
    private const int PerFrame = 24;

    private readonly Func<IEnumerable<char>> partCharacters;
    private IFontAtlas? atlas;
    private IFontHandle? font;
    private readonly Queue<(char Part, Action<IDalamudTextureWrap> Callback)> queue = new();

    /// <param name="partCharacters">Every part the window can show (read once, on the first request).</param>
    public PartTextures(Func<IEnumerable<char>> partCharacters) => this.partCharacters = partCharacters;

    /// <summary>
    /// Asks for a texture of a part. The callback runs on the game's main thread once it is
    /// rendered, within a few frames.
    /// </summary>
    public void Request(char part, Action<IDalamudTextureWrap> callback)
    {
        if (font == null)
        {
            atlas = JapaneseFonts.NewAtlas("FuriganaKanjiParts");
            font = JapaneseFonts.Noto(atlas, TexturePx * 0.8f, JapaneseFonts.Ranges([], partCharacters()));
        }

        queue.Enqueue((part, callback));
    }

    /// <summary>Called from UiBuilder.Draw.</summary>
    public void Draw()
    {
        try
        {
            Render();
        }
        catch (Exception ex)
        {
            queue.Clear();
            Plugin.Log.Error(ex, "[Furigana] could not render a kanji part");
        }
    }

    private void Render()
    {
        if (queue.Count == 0 || font is not { Available: true }) return;

        for (var i = 0; i < PerFrame && queue.Count > 0; i++)
        {
            var (part, callback) = queue.Dequeue();
            callback(RenderOne(part, new Vector2(-9000f - i * 2f * TexturePx, -9000f)));
        }
    }

    private unsafe IDalamudTextureWrap RenderOne(char part, Vector2 origin)
    {
        var wrap = Plugin.TextureProvider.CreateDrawListTexture($"FuriganaKanjiPart{(int)part:X}");
        wrap.Size = new Vector2(TexturePx);

        // Drawn off screen into the background list, then copied into the texture (see BigKanjiTextures).
        var drawList = ImGui.GetBackgroundDrawList();
        using (font.Push())
        {
            var f = ImGui.GetFont();
            var glyph = f.FindGlyph(part);
            var inkCenter = glyph != null
                ? new Vector2((glyph->X0 + glyph->X1) / 2f, (glyph->Y0 + glyph->Y1) / 2f)
                : new Vector2(f.FontSize / 2f);

            drawList.PushClipRect(origin, origin + new Vector2(TexturePx), false);
            drawList.AddText(f, f.FontSize, origin + new Vector2(TexturePx / 2f) - inkCenter, 0xFFFFFFFF, part.ToString());
            drawList.PopClipRect();
        }

        wrap.Draw(drawList, origin, Vector2.One);
        return wrap;
    }

    public void Dispose()
    {
        queue.Clear();
        font?.Dispose();
        atlas?.Dispose();
    }
}
