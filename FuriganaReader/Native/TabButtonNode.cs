using System.Numerics;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.UI;
using KamiToolKit.UI.Nodes;
using KamiToolKit.UI.Nodes.Components;
using KamiToolKit.UI.Nodes.Simplified;

namespace FuriganaReader.Native;

/// <summary>
/// A plain button drawn with the game's tab art, with the tab's gold marker as an on/off light.
/// The game's own tab is a radio button: once selected it ignores clicks, so it cannot be used for
/// a button that is pressed again to undo.
/// </summary>
public sealed class TabButtonNode : ButtonBase
{
    private const string Texture = "ui/uld/TabButtonA.tex";

    public SimpleNineGridNode BackgroundNode { get; }

    /// <summary>The selected-tab art (with the gold marker), laid over the normal art when lit.</summary>
    public SimpleNineGridNode LitNode { get; }

    public TextNode LabelNode { get; }

    public TabButtonNode()
    {
        BackgroundNode = Art(new Vector2(0f, 0f));
        BackgroundNode.AttachNode(this);

        LitNode = Art(new Vector2(0f, 26f));
        LitNode.IsVisible = false;
        LitNode.AttachNode(this);

        LabelNode = new TextNode
        {
            Position = new Vector2(13f, 2f),
            AlignmentType = AlignmentType.Center,
            TextColor = ColorHelper.GetColor(50),
        };
        LabelNode.AttachNode(this);

        // The game's hover, press and disabled looks.
        LoadThreePartTimelines(this, BackgroundNode, LabelNode, new Vector2(13f, 2f));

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

    /// <summary>Shows the gold marker.</summary>
    public bool IsLit
    {
        get => LitNode.IsVisible;
        set => LitNode.IsVisible = value;
    }

    protected override void OnSizeChanged()
    {
        base.OnSizeChanged();

        // Same proportions as the game's tab: the art is a little larger than the button.
        BackgroundNode.Size = new Vector2(Width + 4f, Height + 2f);
        LitNode.Size = BackgroundNode.Size;
        LabelNode.Size = new Vector2(Width - 25f, Height - 4f);
    }

    private static SimpleNineGridNode Art(Vector2 uv) => new()
    {
        Position = new Vector2(-2f, -1f),
        TexturePath = Texture,
        TextureCoordinates = uv,
        TextureSize = new Vector2(88f, 26f),
        LeftOffset = 16,
        RightOffset = 16,
    };
}
