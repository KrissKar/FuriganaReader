using System.Numerics;
using Dalamud.Interface.Textures.TextureWraps;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.UI.Nodes;
using KamiToolKit.UI.Nodes.Components;
using KamiToolKit.UI.Nodes.Simplified;

namespace FuriganaReader.Native;

/// <summary>
/// A square game button (the frame of the kanji tiles) for the native Kanji List's radicals: with
/// a part drawn as an image (the game's fonts lack many parts), or with a text label (the stroke
/// counts, the 部 button).
/// </summary>
public sealed class PartTileNode : ButtonBase
{
    private static readonly Vector3 GoldAdd = new(0.35f, 0.25f, 0.05f);

    public SimpleNineGridNode BackgroundNode { get; }

    /// <summary>A coloured copy of the frame (gold while chosen), not touched by the hover animation.</summary>
    public SimpleNineGridNode TintNode { get; }

    public TextNode LabelNode { get; }

    public ImGuiImageNode GlyphNode { get; }

    public PartTileNode()
    {
        BackgroundNode = Frame();
        BackgroundNode.AttachNode(this);

        TintNode = Frame();
        TintNode.IsVisible = false;
        TintNode.AttachNode(this);

        GlyphNode = new ImGuiImageNode { FitTexture = true, IsVisible = false };
        GlyphNode.AttachNode(this);

        LabelNode = new TextNode { AlignmentType = AlignmentType.Center, FontSize = 16 };
        LabelNode.AttachNode(this);

        // The game's hover and press animations (the label is not moved).
        LoadThreePartTimelines(this, BackgroundNode, LabelNode, Vector2.Zero);

        InitializeComponentEvents();
    }

    public string Text
    {
        set => LabelNode.String = value;
    }

    public uint FontSize
    {
        set => LabelNode.FontSize = value;
    }

    /// <summary>Shows the part's image (the tile owns the texture from now on).</summary>
    public void SetTexture(IDalamudTextureWrap texture)
    {
        GlyphNode.LoadTexture(texture);
        GlyphNode.TextureSize = new Vector2(PartTextures.TexturePx);
        GlyphNode.IsVisible = true;
    }

    /// <summary>Gold while chosen; faded when choosing it would leave no kanji.</summary>
    public void SetState(bool gold, bool faded = false)
    {
        TintNode.IsVisible = gold;
        TintNode.AddColor = gold ? GoldAdd : Vector3.Zero;
        Alpha = faded ? 0.35f : 1f;
    }

    protected override void OnSizeChanged()
    {
        base.OnSizeChanged();

        BackgroundNode.Size = Size;
        TintNode.Size = Size;
        LabelNode.Size = Size;
        // The part's ink fills the middle of its texture; this makes it as large as the kanji tiles' text.
        GlyphNode.Position = Size * 0.06f;
        GlyphNode.Size = Size * 0.88f;
    }

    private static SimpleNineGridNode Frame() => new()
    {
        TexturePath = "ui/uld/BgParts.tex",
        TextureSize = new Vector2(32f, 32f),
        TextureCoordinates = new Vector2(33f, 65f),
        TopOffset = 8f,
        LeftOffset = 8f,
        RightOffset = 8f,
        BottomOffset = 8f,
    };
}
