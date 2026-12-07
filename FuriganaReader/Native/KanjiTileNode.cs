using System.Numerics;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.UI.Nodes;
using KamiToolKit.UI.Nodes.Components;
using KamiToolKit.UI.Nodes.Simplified;

namespace FuriganaReader.Native;

/// <summary>
/// A square game button with a kanji on it: the frame the game uses for its square icon buttons
/// (gear sets, settings), with a text label in place of the icon.
/// </summary>
public sealed class KanjiTileNode : ButtonBase
{
    public SimpleNineGridNode BackgroundNode { get; }

    /// <summary>
    /// A coloured copy of the background for learned and open kanji. The game's hover animation
    /// recolours the background itself, so a tint put on it was briefly replaced by the grey hover
    /// look; this copy is not animated and keeps its colour.
    /// </summary>
    public SimpleNineGridNode TintNode { get; }

    public TextNode LabelNode { get; }

    /// <summary>Colours the tile (green for learned, gold for the open kanji), or none.</summary>
    public void SetTint(Vector3? multiply, Vector3? add)
    {
        TintNode.IsVisible = multiply != null || add != null;
        TintNode.MultiplyColor = multiply ?? Vector3.One;
        TintNode.AddColor = add ?? Vector3.Zero;
    }

    public KanjiTileNode()
    {
        BackgroundNode = Frame();
        BackgroundNode.AttachNode(this);

        TintNode = Frame();
        TintNode.IsVisible = false;
        TintNode.AttachNode(this);

        LabelNode = new TextNode
        {
            AlignmentType = AlignmentType.Center,
            FontSize = 24,
        };
        LabelNode.AttachNode(this);

        // The game's hover and press animations (the label is not moved).
        LoadThreePartTimelines(this, BackgroundNode, LabelNode, Vector2.Zero);

        InitializeComponentEvents();
    }

    public string Text
    {
        set => LabelNode.String = value;
    }

    protected override void OnSizeChanged()
    {
        base.OnSizeChanged();

        BackgroundNode.Size = Size;
        TintNode.Size = Size;
        LabelNode.Size = Size;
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
