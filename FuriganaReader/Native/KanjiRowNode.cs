using System.Numerics;
using FFXIVClientStructs.FFXIV.Component.GUI;
using FuriganaReader.Core;
using KamiToolKit.Core.Interfaces;
using KamiToolKit.UI.Nodes;
using KamiToolKit.UI.Nodes.Components;

namespace FuriganaReader.Native;

/// <summary>One row of the kanji grid: up to <see cref="KanjiRowNode.Columns"/> kanji.</summary>
public sealed class KanjiRow
{
    public KanjiRow(KanjiInfo[] items) => Items = items;

    public KanjiInfo[] Items { get; }
}

/// <summary>
/// A row of kanji tiles in the native Kanji List. The list only creates as many rows as fit on
/// screen and reuses them while scrolling, so even N1's 1232 kanji need about ten rows of buttons.
/// </summary>
public sealed class KanjiRowNode : ListItemNode<KanjiRow>, IListItemNode
{
    public const int Columns = 10;
    public const float Tile = 44f;
    public const float Gap = 6f;

    public static float ItemHeight => Tile + Gap;

    private static readonly Vector3 LearnedMultiply = new(0.45f, 1f, 0.45f);
    private static readonly Vector3 LearnedAdd = new(0f, 0.1f, 0f);
    private static readonly Vector3 OpenAdd = new(0.35f, 0.25f, 0.05f); // the open kanji: warm gold

    private readonly KanjiTileNode[] tiles = new KanjiTileNode[Columns];
    private readonly KanjiInfo?[] shown = new KanjiInfo?[Columns];

    public KanjiRowNode()
    {
        // The row itself is not clickable; its tiles are.
        DisableInteractions();

        for (var i = 0; i < Columns; i++)
        {
            var column = i;
            var tile = new KanjiTileNode
            {
                Position = new Vector2(i * (Tile + Gap), 0f),
                Size = new Vector2(Tile, Tile),
                IsVisible = false,
                OnClick = () => Clicked(column),
            };
            tile.AttachNode(this);
            tiles[i] = tile;

            // Start building the tile's big kanji while the mouse is over it, so it is ready on click.
            tile.AddEvent(AtkEventType.MouseOver, () =>
            {
                if (shown[column] is { } info)
                    (ReferenceData as KanjiListAddon)?.PrepareKanji(info.Kanji);
            });
        }
    }

    protected override void SetNodeData(KanjiRow row)
    {
        for (var i = 0; i < Columns; i++)
        {
            var info = i < row.Items.Length ? row.Items[i] : null;
            shown[i] = info;

            var tile = tiles[i];
            tile.IsVisible = info != null;
            if (info == null) continue;

            tile.Text = info.Kanji.ToString();
            tile.TextTooltip = info.Meanings.Length > 0 ? string.Join(", ", info.Meanings[..System.Math.Min(3, info.Meanings.Length)]) : string.Empty;

            var open = (ReferenceData as KanjiListAddon)?.SelectedKanji == info.Kanji;
            var learned = Plugin.Known.IsLearned(info.Kanji);
            tile.SetTint(
                learned ? LearnedMultiply : open ? Vector3.One : null,
                open ? OpenAdd : learned ? LearnedAdd : null);
        }
    }

    private void Clicked(int column)
    {
        if (shown[column] is { } info)
            (ReferenceData as KanjiListAddon)?.SelectKanji(info);
    }
}
