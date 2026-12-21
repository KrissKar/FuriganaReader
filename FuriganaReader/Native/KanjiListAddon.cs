using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Keys;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Dalamud.Interface.Utility;
using FuriganaReader.Core;
using FuriganaReader.Windows;
using KamiToolKit.Core.Primitives;
using KamiToolKit.UI;
using KamiToolKit.UI.Nodes;
using KamiToolKit.UI.Nodes.Components;
using KamiToolKit.UI.Nodes.Layout;
using Lumina.Text;
using Lumina.Text.ReadOnly;

namespace FuriganaReader.Native;

/// <summary>
/// The Kanji List as a real game window (built with KamiToolKit). It looks like the game's own
/// windows, follows the game's colour theme, and its title bar has the game's scale menu.
///
/// Left: search, the JLPT levels and a grid of kanji tiles. Clicking a tile widens the window and
/// shows the kanji's readings, meanings and example sentences on the right, with a button that marks
/// it as learned. Example sentences get furigana from the normal overlay; the rest of the window is
/// left alone (see <see cref="FuriganaNodes"/>).
/// </summary>
public sealed unsafe class KanjiListAddon : NativeAddon
{
    public const string AddonName = "FuriganaKanjiList";

    /// <summary>
    /// The text nodes of this window that should get furigana (the example sentences). The overlay
    /// skips every other text node here: tiles, titles and readings are not to be annotated.
    /// </summary>
    public static readonly HashSet<nint> FuriganaNodes = new();

    // Layout, in window units at 100%.
    private const float LeftWidth = 520f;   // content width with the panel closed: 10 tiles and the scroll bar
    private const float RightWidth = 524f;
    private const float PanelX = LeftWidth + 16f;
    private const float LeftPad = 12f;     // space between the window's left edge and its content
    private const float BottomPad = 14f;   // extra space under the bottom buttons
    private const float ContentHeight = 640f;

    // At the game's 100% the window is this fraction of the plugin window's size (the plugin
    // window's size looked right at the game's 90%).
    private const float SizeAt100 = 0.9f;

    private static readonly Vector4 SubtitleGold = new(0.93f, 0.82f, 0.57f, 1f);

    // Text sizes.
    private const uint TitlePx = 32;
    private const uint LevelButtonPx = 13;    // the tabs, close to the game's own tab text
    private const float TabHeight = 34f;
    private const float MarkAllWidth = 300f;
    private const uint HeadingPx = 26;
    private const uint ContentPx = 22;
    private const uint CounterPx = 20;
    private const uint RubyPx = 20;
    private const uint ButtonPx = 18;
    private const uint SentencePx = 28;

    private const float BigKanjiSize = 140f;
    private const float PartSize = 36f;
    private int bodyGeneration;

    private static readonly Vector4 Green = new(0.45f, 0.9f, 0.45f, 1f);
    private static readonly Vector4 Dim = new(0.6f, 0.6f, 0.6f, 1f);

    /// <summary>The kanji open in the panel, for the tile highlight.</summary>
    public char SelectedKanji => selected?.Kanji ?? '\0';

    private readonly Plugin plugin;

    private ResNode? content;
    private float layoutScale = 1f;
    private TextNode? searchLabel;
    private TextInputNode? searchInput;
    private readonly TabBarRadioButtonNode?[] levelButtons = new TabBarRadioButtonNode?[5];
    private TextNode? titleText;
    private TextNode? countText;
    private ListNode<KanjiRow, KanjiRowNode>? list;
    private TabButtonNode? markAllButton;

    private VerticalLineNode? divider;
    private TextNode? panelLevelText;
    private TextNode? panelPlaceText;
    private ImGuiImageNode? bigKanji;
    private TextNode? statusText;
    private ScrollingNode<ScrollContentNode>? body;
    private TabButtonNode? hideButton;
    private PartTileNode? radicalsButton;
    private TabButtonNode? studyButton;
    private int partsVersion;

    // The radicals panel: the parts to choose, in place of the kanji panel on the right.
    private const float RadicalsButtonSize = 70f;
    private const float StudyButtonWidth = 160f;
    private const float PartTile = KanjiRowNode.Tile;  // the same size as the kanji tiles
    private const float PartGap = KanjiRowNode.Gap;
    private const float PartsShift = RightWidth + 16f;  // the radicals panel and the gap after it, left of the list
    private bool partsOpen;
    private int partsGeneration;
    private TextNode? partsTitle;
    private TabButtonNode? clearPartsButton;
    private VerticalLineNode? partsDivider;
    private ScrollingNode<ScrollContentNode>? partsBody;
    private readonly List<(PartTileNode Tile, KanjiPart Part)> partTiles = new();
    private readonly List<NodeBase> bodyNodes = new();

    private int level = 5;
    private string search = string.Empty;
    private KanjiInfo? selected;
    private int knownVersion = -1;

    public KanjiListAddon(Plugin plugin)
    {
        this.plugin = plugin;
    }

    /// <summary>Called by a tile when the mouse moves over it.</summary>
    public void PrepareKanji(char kanji) => plugin.BigKanji.Prepare(kanji);

    /// <summary>Called by a tile when clicked. Clicking the open kanji again closes the panel.</summary>
    public void SelectKanji(KanjiInfo info)
    {
        selected = selected?.Kanji == info.Kanji ? null : info;
        SetWindowSize(WindowSize);
        UpdatePanel();

        if (list != null)
            foreach (var row in list.OptionNodes)
                row.Refresh(); // moves the highlight
    }

    /// <summary>
    /// Shows one kanji: switches to its level and opens its panel, opening the window if needed.
    /// Must run on the game's main thread.
    /// </summary>
    public void ShowKanji(KanjiInfo info)
    {
        level = info.Level;
        search = string.Empty;
        selected = info;
        plugin.PartSearch.Clear();
        partsVersion = plugin.PartSearch.Version;
        if (list == null)
        {
            Open(); // OnSetup lays out the level and the panel
            return;
        }

        searchInput?.SetValueSilent(string.Empty);
        SetWindowSize(WindowSize);
        RefreshList(resetScroll: true);
        UpdatePanel();
    }

    protected override void OnSetup(AtkUnitBase* addon, Span<AtkValue> atkValueSpan)
    {
        plugin.Kanji.EnsureLoading();

        // The layout is in the plugin window's units. The game draws windows at its own UI scale,
        // which is usually larger than Dalamud's, so everything sits in one node scaled by the
        // difference: at the game's 100% this window is the size of the plugin window.
        layoutScale = ImGuiHelpers.GlobalScale / Math.Max(0.1f, AtkUnitBase.GetGlobalUIScale()) * SizeAt100;

        // Earlier versions were sized so that 90% looked right, and KamiToolKit remembers the
        // scale. Start once from 100%, which is now that size.
        if (!plugin.Configuration.KanjiListScaleReset)
        {
            addon->SetScale(AtkUnitBase.GetGlobalUIScale(), true);
            plugin.Configuration.KanjiListScaleReset = true;
            plugin.Configuration.Save();
        }

        // Title in capitals and the subtitle in the warm gold of the game's own windows.
        if (WindowNode is KamiToolKit.UI.Nodes.Components.WindowNode window)
            window.SubtitleNode.TextColor = SubtitleGold;
        content = new ResNode
        {
            Position = ContentPosition,
            Size = new Vector2(PanelX + RightWidth, ContentHeight),
            Scale = new Vector2(layoutScale),
        };
        content.AddNodeFlags(NodeFlags.AnchorTop, NodeFlags.AnchorLeft);
        content.AttachNode(this);
        SetWindowSize(WindowSize);

        var o = Vector2.Zero;
        var bottom = ContentHeight;

        // Radicals button on the left: opens the parts to find a kanji by (gold while open).
        radicalsButton = new PartTileNode
        {
            Position = o + new Vector2(0f, 0f),
            Size = new Vector2(RadicalsButtonSize),
            TextTooltip = "Find a kanji by the radicals and parts it is drawn from, without knowing its reading or meaning",
            OnClick = ToggleRadicals,
        };
        radicalsButton.Text = "部";
        radicalsButton.FontSize = 30;
        radicalsButton.LabelNode.Size = new Vector2(RadicalsButtonSize, RadicalsButtonSize - 18f); // 部 above the word
        var radicalsLabel = new TextNode
        {
            Position = new Vector2(0f, RadicalsButtonSize - 26f),
            Size = new Vector2(RadicalsButtonSize, 20f),
            FontSize = 13,
            AlignmentType = AlignmentType.Center,
            String = "Radicals",
        };
        radicalsLabel.AttachNode(radicalsButton);
        Attach(radicalsButton);

        // Search, between the two buttons.
        var searchX = RadicalsButtonSize + 10f;
        var searchWidth = LeftWidth - searchX - StudyButtonWidth - 10f;
        searchLabel = Text("Search", HeadingPx, o + new Vector2(searchX, 0f), new Vector2(300f, 32f));
        searchInput = new TextInputNode
        {
            Position = o + new Vector2(searchX, 34f),
            Size = new Vector2(searchWidth, 36f),
            PlaceholderString = "Kanji, reading or meaning",
            OnInputReceived = value =>
            {
                search = value.ToString().Trim();
                RefreshList(resetScroll: true);
            },
        };
        searchInput.CurrentTextNode.FontSize = ButtonPx;
        searchInput.PlaceholderTextNode.FontSize = ButtonPx;
        Attach(searchInput);

        // Study Guideline on the right: how to learn kanji, in the plugin's guide window.
        studyButton = new TabButtonNode
        {
            Position = o + new Vector2(LeftWidth - StudyButtonWidth, 34f),
            Size = new Vector2(StudyButtonWidth, 36f),
            FontSize = ButtonPx,
            Text = "Study Guideline",
            TextTooltip = "How kanji are built and how to decode a new one",
            OnClick = () =>
            {
                plugin.ToggleStudyGuide(StudySubject.Kanji);
                SetLit(studyButton, false); // restores the button's look (the click toggles it)
            },
        };
        Attach(studyButton);
        Attach(new HorizontalLineNode { Position = o + new Vector2(0f, 78f), Size = new Vector2(LeftWidth, 4f) });

        // Level tabs in a row across the top, like the tabs of the game's own windows.
        // The tab art has a slanted, partly empty end, so the tabs slightly overlap: that leaves the
        // few pixels between the slants that the game's own tabs have. (-12 touches, -6 is a pixel too close.)
        const float tabGap = -5f;
        var tabWidth = (LeftWidth - tabGap * 4f) / 5f;
        for (var i = 0; i < 5; i++)
        {
            var n = 5 - i;
            var button = new TabBarRadioButtonNode
            {
                Position = o + new Vector2(i * (tabWidth + tabGap), 92f),
                Size = new Vector2(tabWidth, TabHeight),
                FontSize = LevelButtonPx,
                OnClick = () =>
                {
                    level = n;
                    search = string.Empty;
                    searchInput?.SetValueSilent(string.Empty);
                    plugin.PartSearch.Clear(); // a level shows all its kanji
                    partsVersion = plugin.PartSearch.Version;
                    RefreshList(resetScroll: true);
                },
            };
            Attach(button);
            levelButtons[i] = button;
        }

        // Grid: title, count, the tiles, and the button that marks the whole level.
        const float tilesWidth = KanjiRowNode.Columns * (KanjiRowNode.Tile + KanjiRowNode.Gap) - KanjiRowNode.Gap;
        const float listWidth = LeftWidth;
        var gridX = 0f;
        var gridTop = 92f + TabHeight + 12f;
        titleText = Text(string.Empty, TitlePx, o + new Vector2(gridX, gridTop), new Vector2(300f, 40f));
        countText = Text(string.Empty, CounterPx, o + new Vector2(gridX, gridTop + 8f), new Vector2(tilesWidth, 24f));
        countText.AlignmentType = AlignmentType.Right;

        list = new ListNode<KanjiRow, KanjiRowNode>
        {
            NodeReferenceData = this,
            EnableSelection = false,
            Position = o + new Vector2(gridX, gridTop + 48f),
            Size = new Vector2(listWidth, bottom - gridTop - 48f - 50f),
        };
        Attach(list);

        markAllButton = new TabButtonNode
        {
            // Centred under the tiles (10 tiles and the gaps between them).
            Position = o + new Vector2(gridX + (tilesWidth - MarkAllWidth) / 2f, bottom - 38f),
            Size = new Vector2(MarkAllWidth, 36f),
            FontSize = ButtonPx,
            TextTooltip = "Hold Ctrl and click to change every kanji in this level",
            OnClick = () =>
            {
                MarkLevel();
                RefreshLearned(); // restores the button's look (the click toggles it)
            },
        };
        Attach(markAllButton);

        // The kanji panel on the right (shown while a kanji is open).
        divider = new VerticalLineNode { Position = o + new Vector2(LeftWidth + 10f, 0f), Width = 4f, Height = bottom };
        Attach(divider);

        panelLevelText = Text(string.Empty, CounterPx, o + new Vector2(PanelX, 0f), new Vector2(RightWidth, 24f));
        panelPlaceText = Text(string.Empty, CounterPx, o + new Vector2(PanelX, 0f), new Vector2(RightWidth - 12f, 24f));
        panelPlaceText.AlignmentType = AlignmentType.Right;

        bigKanji = new ImGuiImageNode
        {
            Position = o + new Vector2(PanelX + (RightWidth - BigKanjiSize) / 2f, 26f),
            Size = new Vector2(BigKanjiSize),
            FitTexture = true,
            IsVisible = false,
        };
        Attach(bigKanji);

        statusText = Text(string.Empty, CounterPx, o + new Vector2(PanelX, 172f), new Vector2(RightWidth, 24f));
        statusText.AlignmentType = AlignmentType.Center;

        body = new ScrollingNode<ScrollContentNode>(new ScrollContentNode
        {
            NodeFlags = NodeFlags.AnchorTop | NodeFlags.AnchorLeft | NodeFlags.Visible | NodeFlags.Enabled | NodeFlags.EmitsEvents,
        })
        {
            Position = o + new Vector2(PanelX, 204f),
            Size = new Vector2(RightWidth, bottom - 204f - 50f),
        };
        Attach(body);

        hideButton = new TabButtonNode
        {
            Position = o + new Vector2(PanelX + (RightWidth - 180f) / 2f, bottom - 36f),
            Size = new Vector2(180f, 34f),
            FontSize = ButtonPx,
            OnClick = () =>
            {
                ToggleLearned();
                UpdateStatus(); // restores the button's look (the click toggles it)
            },
        };
        Attach(hideButton);

        // The radicals panel on the right (shown in place of the kanji panel).
        // The radicals panel, left of the list: the content moves right to make room for it.
        var partsX = -PartsShift;
        partsTitle = Text("Radicals", HeadingPx, o + new Vector2(partsX, 0f), new Vector2(RightWidth - 130f, 32f));
        clearPartsButton = new TabButtonNode
        {
            Position = o + new Vector2(partsX + RightWidth - 120f, 0f),
            Size = new Vector2(110f, 34f),
            FontSize = ButtonPx,
            Text = "Clear",
            TextTooltip = "Unselect every chosen part",
            OnClick = () =>
            {
                plugin.PartSearch.Clear();
                SetLit(clearPartsButton, false);
            },
        };
        Attach(clearPartsButton);

        partsBody = new ScrollingNode<ScrollContentNode>(new ScrollContentNode
        {
            NodeFlags = NodeFlags.AnchorTop | NodeFlags.AnchorLeft | NodeFlags.Visible | NodeFlags.Enabled | NodeFlags.EmitsEvents,
        })
        {
            Position = o + new Vector2(partsX, 44f),
            Size = new Vector2(RightWidth, bottom - 44f),
        };
        Attach(partsBody);

        partsDivider = new VerticalLineNode { Position = o + new Vector2(-10f, 0f), Width = 4f, Height = bottom };
        Attach(partsDivider);

        RefreshList(resetScroll: true);
        UpdatePanel();
    }

    protected override void OnUpdate(AtkUnitBase* addon)
    {
        // Data loads in the background; fill the list once it is there.
        if (plugin.Kanji.Ready && list != null && list.Options.Count == 0 && search.Length == 0)
            RefreshList(resetScroll: true);

        // Parts chosen in the parts window change the kanji shown.
        if (partsVersion != plugin.PartSearch.Version)
        {
            partsVersion = plugin.PartSearch.Version;
            RefreshList(resetScroll: true);
            UpdatePartTiles();
        }

        // The parts load with the kanji; build the grid once they are there.
        if (partsOpen && partTiles.Count == 0 && plugin.Kanji.Ready)
            BuildPartsGrid();

        // Learned kanji can change elsewhere (the panel, or another copy of the setting).
        if (knownVersion != Plugin.Known.Version)
        {
            knownVersion = Plugin.Known.Version;
            RefreshLearned();
        }

        list?.Update();

        // Marking a whole level needs Ctrl held; the button is greyed out until then.
        if (markAllButton != null)
            markAllButton.IsEnabled = Plugin.KeyState[VirtualKey.CONTROL];

        // The markers follow the real state (learning can also change from the tiles' level button).
        if (!Filtering)
        {
            var levelKanji = plugin.Kanji.Level(level);
            SetLit(markAllButton, levelKanji.Count > 0 && levelKanji.All(k => Plugin.Known.IsLearned(k.Kanji)));
        }

        SetLit(hideButton, selected != null && Plugin.Known.IsLearned(selected.Kanji));
    }

    protected override void OnFinalize(AtkUnitBase* addon)
    {
        base.OnFinalize(addon);

        bodyGeneration++; // part textures still on their way have no node to go to
        FuriganaNodes.Clear();
        bodyNodes.Clear();
        content = null;
        searchLabel = null;
        searchInput = null;
        Array.Clear(levelButtons);
        titleText = null;
        countText = null;
        list = null;
        markAllButton = null;
        divider = null;
        panelLevelText = null;
        panelPlaceText = null;
        bigKanji = null;
        statusText = null;
        body = null;
        hideButton = null;
        partsGeneration++; // part textures still on their way have no tile to go to
        partTiles.Clear();
        radicalsButton = null;
        studyButton = null;
        partsTitle = null;
        clearPartsButton = null;
        partsBody = null;
        partsDivider = null;
    }


    // The radicals panel opens and closes on its own; the kanji panel stays as it is.
    private void ToggleRadicals()
    {
        SetPartsOpen(!partsOpen);
        SetWindowSize(WindowSize);
        UpdatePanel();
    }

    // The content's place in the window: moved right while the radicals panel is open on its left.
    private Vector2 ContentPosition =>
        ContentStartPosition + new Vector2((LeftPad + (partsOpen ? PartsShift : 0f)) * layoutScale, 0f);

    // Opens or closes the radicals panel. The window grows or shrinks on its left, so the list
    // stays where it is on screen.
    private void SetPartsOpen(bool open)
    {
        if (partsOpen == open) return;
        partsOpen = open;
        if (content == null) return;

        content.Position = ContentPosition;
        var addon = InternalAddon;
        if (addon != null)
        {
            var move = (open ? -PartsShift : PartsShift) * layoutScale * addon->Scale;
            SetWindowPosition(new Vector2(addon->X + move, addon->Y));
        }
    }

    // Every part in a flow of tiles, by stroke count, each count starting with a gold number (like Jisho).
    private void BuildPartsGrid()
    {
        if (partsBody == null || !plugin.Kanji.Ready) return;

        var content = partsBody.ContentNode;
        var columns = (int)((RightWidth - 16f + PartGap) / (PartTile + PartGap));
        var generation = partsGeneration;
        var i = 0;

        foreach (var group in plugin.Kanji.Parts.OrderBy(p => p.Strokes).ThenBy(p => p.Index).GroupBy(p => p.Strokes))
        {
            var number = new TextNode
            {
                Position = Cell(i++),
                Size = new Vector2(PartTile),
                FontSize = 20,
                AlignmentType = AlignmentType.Center,
                TextColor = SubtitleGold,
                String = group.Key.ToString(),
            };
            number.AttachNode(content);

            foreach (var part in group)
            {
                var tile = new PartTileNode
                {
                    Position = Cell(i++),
                    Size = new Vector2(PartTile),
                    TextTooltip = part.Meaning.Length > 0 ? part.Meaning : part.Shown.ToString(),
                    OnClick = () => plugin.PartSearch.Toggle(part),
                };
                tile.AttachNode(content);
                partTiles.Add((tile, part));

                plugin.PartTextures.Request(part.Shown, texture =>
                {
                    if (generation != partsGeneration)
                    {
                        texture.Dispose();
                        return;
                    }

                    tile.SetTexture(texture);
                    tile.GlyphNode.Color = ColorHelper.GetColor(8); // the theme's text colour
                });
            }
        }

        var rows = (i + columns - 1) / columns;
        content.ContentHeight = rows * (PartTile + PartGap) + 8f;
        content.Size = new Vector2(RightWidth, content.ContentHeight);
        partsBody.UpdateLayout();
        partsBody.ScrollToStart();
        UpdatePartTiles();

        Vector2 Cell(int n) => new(n % columns * (PartTile + PartGap), n / columns * (PartTile + PartGap));
    }

    // Chosen parts in gold; parts that would leave no kanji faded.
    private void UpdatePartTiles()
    {
        var parts = plugin.PartSearch;
        foreach (var (tile, part) in partTiles)
            tile.SetState(parts.IsChosen(part), !parts.IsPossible(part));

        if (partsTitle != null)
            partsTitle.String = parts.Active ? $"Radicals ({parts.Chosen.Count} chosen)" : "Radicals";
        if (clearPartsButton != null) clearPartsButton.IsVisible = partsOpen && parts.Active;
        radicalsButton?.SetState(partsOpen || parts.Active);
    }

    // Whether the tiles are search results or kanji with chosen parts, not a level.
    private bool Filtering => search.Length > 0 || plugin.PartSearch.Active;

    // The tiles shown now: the chosen level, the search results, or the kanji with the chosen parts
    // (of the search results, when there is a search too).
    private IReadOnlyList<KanjiInfo> CurrentKanji()
    {
        var parts = plugin.PartSearch;
        return search.Length > 0 ? parts.Filter(Search(plugin.Kanji, search))
            : parts.Active ? parts.Matches
            : plugin.Kanji.Level(level);
    }


    private void RefreshList(bool resetScroll)
    {
        if (list == null) return;

        var kanji = CurrentKanji();
        var rows = new List<KanjiRow>();
        for (var i = 0; i < kanji.Count; i += KanjiRowNode.Columns)
            rows.Add(new KanjiRow(kanji.Skip(i).Take(KanjiRowNode.Columns).ToArray()));

        list.AutoResetScroll = resetScroll;
        list.Options = rows;
        RefreshLearned();
    }

    // Everything that shows learned state: tiles, counts, level buttons and the panel.
    private void RefreshLearned()
    {
        var data = plugin.Kanji;
        var kanji = CurrentKanji();
        var learned = kanji.Count(k => Plugin.Known.IsLearned(k.Kanji));
        var searching = Filtering;

        if (titleText != null) titleText.String = plugin.PartSearch.Active ? "By parts" : searching ? "Search" : $"JLPT N{level}";
        if (countText != null) countText.String = searching ? $"{kanji.Count} found" : $"{learned}/{kanji.Count} learned";

        for (var i = 0; i < 5; i++)
        {
            var n = 5 - i;
            if (levelButtons[i] is not { } button) continue;

            button.String = $"JLPT N{n}";

            // The chosen level looks like the game's selected tab.
            button.IsSelected = !searching && n == level;
            button.IsChecked = !searching && n == level;
        }

        if (markAllButton != null)
        {
            markAllButton.IsVisible = !searching && kanji.Count > 0;
            markAllButton.Text = $"Mark all of N{level} as learned";

            // The marker at its left end shows that the whole level is learned.
            SetLit(markAllButton, learned == kanji.Count && kanji.Count > 0);
        }

        if (list != null)
            foreach (var row in list.OptionNodes)
                row.Refresh();

        UpdatePartTiles();
        UpdateStatus();
    }

    private void MarkLevel()
    {
        if (Filtering) return;
        if (!Plugin.KeyState[VirtualKey.CONTROL]) return; // a stray click must not change a whole level

        var kanji = plugin.Kanji.Level(level);
        var all = kanji.All(k => Plugin.Known.IsLearned(k.Kanji));
        Plugin.Known.SetMany(kanji.Select(k => k.Kanji), !all);
    }

    private void ToggleLearned()
    {
        if (selected == null) return;
        Plugin.Known.Set(selected.Kanji, !Plugin.Known.IsLearned(selected.Kanji));
    }

    // Shows or hides the panel and fills it for the selected kanji.
    private void UpdatePanel()
    {
        var open = selected != null;
        foreach (var node in new NodeBase?[] { panelLevelText, panelPlaceText, statusText, body, hideButton })
            if (node != null) node.IsVisible = open;
        if (divider != null) divider.IsVisible = open;
        foreach (var node in new NodeBase?[] { partsTitle, partsBody, partsDivider })
            if (node != null) node.IsVisible = partsOpen;
        if (partsOpen && partTiles.Count == 0) BuildPartsGrid();
        UpdatePartTiles();
        if (bigKanji != null) bigKanji.IsVisible = false; // until its texture is ready

        ClearBody();
        if (selected is not { } info) return;

        var levelList = plugin.Kanji.Level(info.Level);
        if (panelLevelText != null) panelLevelText.String = $"JLPT N{info.Level}";
        if (panelPlaceText != null) panelPlaceText.String = $"{info.Index + 1}/{levelList.Count}";

        var kanji = info.Kanji;
        plugin.BigKanji.Request(kanji, texture =>
        {
            if (bigKanji == null || selected?.Kanji != kanji)
            {
                texture.Dispose();
                return;
            }

            bigKanji.LoadTexture(texture);
            bigKanji.TextureSize = new Vector2(BigKanjiTextures.TexturePx);
            bigKanji.Color = ColorHelper.GetColor(8); // the theme's text colour
            bigKanji.IsVisible = true;
        });

        UpdateStatus();
        BuildBody(info);
    }

    private void UpdateStatus()
    {
        if (selected == null || statusText == null || hideButton == null) return;

        var learned = Plugin.Known.IsLearned(selected.Kanji);
        statusText.String = learned ? "Learned" : "Not yet learned";
        statusText.TextColor = learned ? Green : ColorHelper.GetColor(8) with { W = 0.65f };
        hideButton.Text = "Hide Furigana";
        SetLit(hideButton, learned); // the marker: this kanji's furigana is hidden
    }

    private void ClearBody()
    {
        bodyGeneration++; // part textures still on their way are for the old body
        foreach (var node in bodyNodes)
            node.Dispose();
        bodyNodes.Clear();
        FuriganaNodes.Clear();
    }

    // Readings, meanings and example sentences, stacked in the scrolling area.
    private void BuildBody(KanjiInfo info)
    {
        if (body == null) return;

        var content = body.ContentNode;
        var width = RightWidth - 20f; // room for the scroll bar
        var y = 0f;

        // Readings: kunyomi on the left, onyomi on the right.
        y = Heading("Readings", content, width, y);
        var half = width / 2f;
        BodyText("Kunyomi", ContentPx, content, new Vector2(0f, y), new Vector2(half, 28f)).Alpha = 0.7f;
        BodyText("Onyomi", ContentPx, content, new Vector2(half + 8f, y), new Vector2(half, 28f)).Alpha = 0.7f;
        y += 30f;

        var columnTop = y - 30f;
        var kun = info.Kun.Length > 0 ? info.Kun : new[] { "-" };
        var on = info.On.Select(TextUtil.ToKatakana).DefaultIfEmpty("-").ToArray();
        for (var i = 0; i < Math.Max(kun.Length, on.Length); i++)
        {
            if (i < kun.Length) BodyText(KunReading(kun[i]), ContentPx, content, new Vector2(0f, y), new Vector2(half, 28f));
            if (i < on.Length) BodyText(on[i], ContentPx, content, new Vector2(half + 8f, y), new Vector2(half, 28f));
            y += 28f;
        }

        // The line between the two columns.
        var columnLine = new VerticalLineNode { Position = new Vector2(half + 2f, columnTop), Width = 4f, Height = y - columnTop };
        columnLine.AttachNode(content);
        bodyNodes.Add(columnLine);

        // Meanings, numbered.
        y = Heading("Meanings", content, width, y + 6f);
        var meanings = info.Meanings.Length > 0 ? info.Meanings : new[] { "-" };
        for (var i = 0; i < meanings.Length; i++)
        {
            var text = info.Meanings.Length > 0 ? $"{i + 1}. {meanings[i]}" : meanings[i];
            var node = BodyText(text, ContentPx, content, new Vector2(0f, y), new Vector2(width, 28f), wrap: true);
            y += Math.Max(28f, node.GetTextDrawSize(false).Y + 2f);
        }

        y = BuildParts(info, content, width, y);

        // Example sentences: the sentence (with furigana from the overlay), its translation and the
        // word it shows, all centred.
        y = Heading(info.Examples.Length > 1 ? "Example Sentences" : "Example Sentence", content, width, y + 6f);
        if (info.Examples.Length == 0)
        {
            BodyText("No example sentence for this kanji yet.", ContentPx, content, new Vector2(0f, y), new Vector2(width, 28f)).Alpha = 0.7f;
            y += 30f;
        }

        foreach (var ex in info.Examples)
        {
            y += 8f + RubyPx + 2f; // room for the furigana above the first line

            var sentence = BodyText(ex.Japanese, SentencePx, content, new Vector2(0f, y), new Vector2(width, 40f), wrap: true);
            sentence.AlignmentType = AlignmentType.Top;
            sentence.LineSpacing = SentencePx + RubyPx + 6; // room for the furigana between lines
            sentence.Height = sentence.GetTextDrawSize(false).Y;
            FuriganaNodes.Add((nint)sentence.Node);
            y += sentence.Height + 4f;

            var english = BodyText(ex.English, ContentPx, content, new Vector2(0f, y), new Vector2(width, 28f), wrap: true);
            english.AlignmentType = AlignmentType.Top;
            y += Math.Max(28f, english.GetTextDrawSize(false).Y + 2f);

            var word = BodyText($"{ex.Word}（{ex.WordReading}）", RubyPx, content, new Vector2(0f, y), new Vector2(width, 26f));
            word.AlignmentType = AlignmentType.Top;
            word.Alpha = 0.7f;
            y += 30f;
        }

        content.ContentHeight = y + 8f;
        content.Size = new Vector2(width, content.ContentHeight);
        body.UpdateLayout();
        body.ScrollToStart();
    }

    // The parts the kanji is drawn from, each with its meaning, in two columns. The game's fonts
    // lack many parts, so each is an image rendered with Noto (see PartTextures).
    private float BuildParts(KanjiInfo info, NodeBase content, float width, float y)
    {
        var all = plugin.Kanji.PartsOf(info.Kanji);
        if (all.Length == 0) return y;

        y = Heading("Parts", content, width, y + 6f);
        var isPart = all.Length == 1 && all[0].Shown == info.Kanji;
        if (isPart)
        {
            BodyText("A basic part itself, found in other kanji.", ContentPx, content, new Vector2(0f, y), new Vector2(width, 28f)).Alpha = 0.7f;
            y += 32f;
        }

        var half = width / 2f;
        var column = 0;
        var generation = bodyGeneration;
        foreach (var part in all)
        {
            if (!isPart && part.Shown == info.Kanji) continue;
            var x = column == 0 ? 0f : half + 8f;

            var image = new ImGuiImageNode
            {
                Position = new Vector2(x, y),
                Size = new Vector2(PartSize),
                FitTexture = true,
                IsVisible = false,
            };
            image.AttachNode(content);
            bodyNodes.Add(image);
            plugin.PartTextures.Request(part.Shown, texture =>
            {
                if (generation != bodyGeneration)
                {
                    texture.Dispose(); // another kanji is shown now
                    return;
                }

                image.LoadTexture(texture);
                image.TextureSize = new Vector2(PartTextures.TexturePx);
                image.Color = SubtitleGold;
                image.IsVisible = true;
            });

            BodyText(part.Meaning, ContentPx, content, new Vector2(x + PartSize + 8f, y + (PartSize - 28f) / 2f), new Vector2(half - PartSize - 16f, 28f));

            column = 1 - column;
            if (column == 0) y += PartSize + 6f;
        }

        return column == 1 ? y + PartSize + 6f : y;
    }

    private float Heading(string text, NodeBase parent, float width, float y)
    {
        BodyText(text, HeadingPx, parent, new Vector2(0f, y), new Vector2(width, 32f));
        y += 34f;

        var line = new HorizontalLineNode { Position = new Vector2(0f, y), Size = new Vector2(width, 4f) };
        line.AttachNode(parent);
        bodyNodes.Add(line);
        return y + 8f;
    }

    // A kun reading like なが.い: the part after the dot is okurigana (written in kana after the
    // kanji), shown dimmer. A dash marks a prefix or suffix reading.
    private static ReadOnlySeString KunReading(string reading)
    {
        var text = reading.Replace('-', '～');
        var dot = text.IndexOf('.');
        if (dot < 0) return text;

        return new SeStringBuilder()
            .Append(text[..dot])
            .PushColorRgba(Dim)
            .Append(text[(dot + 1)..])
            .PopColor()
            .ToReadOnlySeString();
    }

    // Shows a button's gold marker or not.
    private static void SetLit(TabButtonNode? button, bool lit)
    {
        if (button != null && button.IsLit != lit) button.IsLit = lit;
    }

    private TextNode BodyText(string text, uint fontSize, NodeBase parent, Vector2 position, Vector2 size, bool wrap = false)
        => BodyText((ReadOnlySeString)text, fontSize, parent, position, size, wrap);

    private TextNode BodyText(ReadOnlySeString text, uint fontSize, NodeBase parent, Vector2 position, Vector2 size, bool wrap = false)
    {
        var node = new TextNode
        {
            Position = position,
            Size = size,
            FontSize = fontSize,
            LineSpacing = fontSize + 4,
        };
        if (wrap) node.AddTextFlags(TextFlags.WordWrap, TextFlags.MultiLine);
        node.String = text;
        node.AttachNode(parent);
        bodyNodes.Add(node);
        return node;
    }

    private TextNode Text(string text, uint fontSize, Vector2 position, Vector2 size)
    {
        var node = new TextNode
        {
            Position = position,
            Size = size,
            FontSize = fontSize,
            LineSpacing = fontSize + 4,
            String = text,
        };
        Attach(node);
        return node;
    }

    // Everything goes in the scaled content node. Nodes are pinned to the top left: without anchors
    // the game spreads them out in proportion when the window is resized.
    private void Attach(NodeBase node)
    {
        node.AddNodeFlags(NodeFlags.AnchorTop, NodeFlags.AnchorLeft);
        if (content != null) node.AttachNode(content);
        else node.AttachNode(this);
    }

    // The window around the content: the title bar and padding are not scaled, the content is.
    // The radicals panel adds its width on the left, an open kanji its panel on the right.
    private Vector2 WindowSize
    {
        get
        {
            var start = ContentStartPosition;
            var units = new Vector2(LeftPad + (partsOpen ? PartsShift : 0f) + (selected != null ? PanelX + RightWidth : LeftWidth), ContentHeight);
            return new Vector2(start.X * 2f, start.Y + start.X) + (units + new Vector2(0f, BottomPad)) * layoutScale;
        }
    }

    private static List<KanjiInfo> Search(KanjiData data, string query)
    {
        var kana = TextUtil.ToHiragana(query);
        var results = new List<KanjiInfo>();

        foreach (var k in data.All)
        {
            if (query.Contains(k.Kanji) ||
                k.On.Any(r => r.StartsWith(kana, StringComparison.Ordinal)) ||
                k.Kun.Any(r => r.Replace(".", string.Empty).Replace("-", string.Empty).StartsWith(kana, StringComparison.Ordinal)) ||
                k.Meanings.Any(m => m.Contains(query, StringComparison.OrdinalIgnoreCase)))
            {
                results.Add(k);
            }
        }

        return results;
    }
}

/// <summary>
/// The content of the panel's scrolling area. The scrolling area resets its content's height to its
/// own visible height whenever it lays out; this node keeps the height of what is actually in it,
/// so the scroll range is right.
/// </summary>
public sealed class ScrollContentNode : ResNode
{
    public float ContentHeight { get; set; }

    public override Vector2 Size
    {
        get => base.Size;
        set => base.Size = new Vector2(value.X, ContentHeight > 0f ? ContentHeight : value.Y);
    }

    public override float Height
    {
        get => base.Height;
        set => base.Height = ContentHeight > 0f ? ContentHeight : value;
    }
}
