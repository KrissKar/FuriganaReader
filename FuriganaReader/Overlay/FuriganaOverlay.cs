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

/// <summary>Geometry helpers for game UI nodes.</summary>
internal static unsafe class NodeGeometry
{
    /// <summary>
    /// Real on-screen scale of a node: its own scale times the scale of every parent up to the
    /// window's root node. The root carries the HUD base size and the per-window scale, so both
    /// settings are included. Read it every frame, never cache it.
    /// </summary>
    public static Vector2 Scale(AtkResNode* node)
    {
        var scale = Vector2.One;
        for (var n = node; n != null; n = n->ParentNode)
            scale *= new Vector2(n->ScaleX, n->ScaleY);
        return scale;
    }

    /// <summary>Combined opacity of a node and all its parents, 0 to 1 (handles windows fading in or out).</summary>
    public static float Alpha(AtkResNode* node)
    {
        var alpha = 1f;
        for (var n = node; n != null; n = n->ParentNode)
            alpha *= n->Color.A / 255f;
        return alpha;
    }

    /// <summary>A node can be marked visible while a group above it is hidden. Check all parents.</summary>
    public static bool IsEffectivelyVisible(AtkResNode* node)
    {
        for (var n = node; n != null; n = n->ParentNode)
            if ((n->NodeFlags & NodeFlags.Visible) == 0)
                return false;
        return true;
    }

    /// <summary>
    /// The screen area the node is clipped to: the overlap of every parent that clips its children
    /// (scrolling lists and the like). Returns false when nothing clips the node.
    /// </summary>
    public static bool TryGetClip(AtkResNode* node, out Vector2 min, out Vector2 max)
    {
        min = new Vector2(float.MinValue);
        max = new Vector2(float.MaxValue);
        var found = false;

        for (var n = node->ParentNode; n != null; n = n->ParentNode)
        {
            if ((n->NodeFlags & NodeFlags.Clip) == 0) continue;

            var scale = Scale(n);
            var w = n->Width * scale.X;
            var h = n->Height * scale.Y;
            if (w <= 1f || h <= 1f) continue;

            var nMin = new Vector2(n->ScreenX, n->ScreenY);
            min = Vector2.Max(min, nMin);
            max = Vector2.Min(max, nMin + new Vector2(w, h));
            found = true;
        }

        return found;
    }
}

/// <summary>
/// Draws furigana directly above the kanji of game text. TextCapture calls Collect for every
/// open window during the game's draw. Collect works out where each reading goes, and Draw
/// (called from the ImGui pass) paints them. Positions are recalculated every frame, so
/// moving or rescaling a window keeps the furigana attached to the text.
///
/// Where each character sits is measured by the game's own text layout (GetTextDrawSize), so it
/// matches the real font, including narrow kana and brackets. Measuring is done once per piece
/// of text and remembered.
/// </summary>
public sealed unsafe class FuriganaOverlay : IDisposable
{
    private readonly record struct RubySpan(int Start, int Length, string Ruby);

    private readonly record struct RubyItem(
        string Reading, float CenterX, float Y, float Px, uint Color, uint Edge, int Group,
        bool HasClip, Vector2 ClipMin, Vector2 ClipMax, int StackKey);

    /// <summary>A window's on-screen rectangle and where it sits in the front-to-back order.</summary>
    private readonly record struct WindowRect(string Name, int Layer, int Order, Vector2 Min, Vector2 Max)
    {
        // Higher layer is in front. Inside a layer, a higher draw order is in front.
        public int StackKey => (Layer << 16) | (Order & 0xFFFF);
    }

    private readonly record struct BoxItem(Vector2 Min, Vector2 Max, uint Color, string? Label);

    // Colors and Edges: per character colour from the text's own colour codes (0 = node colour), or null.
    private sealed record TextInfo(string Clean, bool HasKanji, uint[]? Colors, uint[]? Edges);

    private readonly record struct LayoutKey(string Text, byte FontSize, byte CharSpacing, byte LineSpacing, int Width, byte Px);

    /// <summary>Character positions of one piece of text, in the node's own units (before any scaling).</summary>
    private sealed class TextLayout
    {
        public readonly float[] X;   // left edge of each character within its line
        public readonly float[] Adv; // width of each character
        public readonly int[] Line;  // which line each character is on
        public float[] LineWidth = Array.Empty<float>();
        public int LineCount = 1;
        public float Em;             // width of a full-width character
        public float OneLine;        // height of a single line (the first line has no spacing added)
        public float BlockHeight;    // height of the whole text block

        public TextLayout(int length)
        {
            X = new float[length];
            Adv = new float[length];
            Line = new int[length];
        }
    }

    // Lines are not allowed to start with these.
    private const string NoBreakBefore = "。、，．」』）】！？!?,.:;";

    // Very long texts are skipped, measuring them would take too many calls.
    private const int MaxTextLength = 1200;

    private static readonly (float X, float Y)[] EdgeOffsets = { (-1f, 0f), (1f, 0f), (0f, -1f), (0f, 1f) };

    private readonly FuriganaService furigana;
    private readonly Meanings meanings;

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
    private readonly IFontHandle meaningFont;
    private Vector2 mouse = new(-10000f);
    private bool mouseFree;
    private bool haveHover;
    private HoverWord hovered;
    private readonly Configuration config;

    private readonly List<RubyItem> rubies = new();
    private readonly List<BoxItem> boxes = new();
    private readonly Dictionary<string, TextInfo> textCache = new();
    private readonly Dictionary<LayoutKey, TextLayout> layouts = new();
    private readonly ConditionalWeakTable<Token[], RubySpan[]> spanCache = new();

    private byte[] utf8 = new byte[1024];
    private string currentAddon = string.Empty;
    private int nextGroup;
    private bool lastLogMeasurements;
    private int currentStackKey;
    // Furigana is this fraction of its text's size, but never smaller than the "Furigana text size" setting.
    private const float RubyRatio = 0.62f;

    private readonly FuriganaTooltips roomy;
    private string? dumpTarget;

    // Windows whose content is clipped by the game in a way node flags do not show (the map hides
    // everything outside its frame). For these, furigana is clipped to the window itself.
    private static readonly HashSet<string> ClipToWindow = new(StringComparer.Ordinal) { "AreaMap" };

    private bool windowClipActive;
    private Vector2 windowClipMin;
    private Vector2 windowClipMax;
    private readonly List<WindowRect> windows = new();
    private readonly HashSet<string> loggedAddons = new();

    public FuriganaOverlay(FuriganaService furigana, Meanings meanings, Configuration config)
    {
        this.furigana = furigana;
        this.meanings = meanings;
        this.config = config;
        roomy = new FuriganaTooltips(config);

        // The game's own UI font, so the meaning box reads like part of the game.
        meaningFont = Plugin.PluginInterface.UiBuilder.FontAtlas.NewGameFontHandle(
            new GameFontStyle(GameFontFamilyAndSize.Axis14));
    }

    public void Dispose()
    {
        roomy.Dispose();
        meaningFont.Dispose();
    }

    /// <summary>The next time the named window is drawn, its node tree is written to the log once.</summary>
    public void RequestDump(string addonName) => dumpTarget = addonName.Trim();

    // Debug: writes every node of a window (id, type, position, size, text) to the log, so layouts of
    // game windows such as tooltips can be studied.
    private void DumpWindow(string name, AtkUnitBase* addon)
    {
        var lines = new List<string>();
        var root = addon->RootNode;
        lines.Add($"[Furigana] dump {name}: x={addon->X} y={addon->Y} scale={addon->Scale:0.###} " +
                  $"layer={(int)addon->DepthLayer} order={(int)(ushort)addon->DrawOrderIndex} " +
                  $"root={(root != null ? $"{root->Width}x{root->Height}" : "none")}");

        DumpNodes(&addon->UldManager, 0, lines);

        // The log keeps long messages, but splitting keeps each one easy to copy.
        for (var i = 0; i < lines.Count; i += 80)
            Plugin.Log.Information("{Message}", string.Join("\n", lines.GetRange(i, Math.Min(80, lines.Count - i))));
    }

    private static void DumpNodes(AtkUldManager* manager, int depth, List<string> lines)
    {
        if (depth > 6) return;

        var pad = new string(' ', depth * 2);
        for (var i = 0; i < manager->NodeListCount; i++)
        {
            var node = manager->NodeList[i];
            if (node == null) continue;

            var parent = node->ParentNode != null ? node->ParentNode->NodeId.ToString() : "-";
            var vis = (node->NodeFlags & NodeFlags.Visible) != 0 ? "V" : "h";
            var line = $"{pad}#{node->NodeId} {node->Type} {vis} pos={node->X:0.#},{node->Y:0.#} " +
                       $"size={node->Width}x{node->Height} scale={node->ScaleX:0.##} parent={parent} prio={node->Priority}";

            if (node->Type == NodeType.Text)
            {
                var tn = (AtkTextNode*)node;
                var text = TextUtil.Clean(tn->NodeText.ToString()).Replace('\n', '|');
                if (text.Length > 70) text = text[..70] + "...";
                line += $" font={tn->FontSize} align={tn->AlignmentFontType} lineSp={tn->LineSpacing} " +
                        $"color={tn->TextColor.R:X2}{tn->TextColor.G:X2}{tn->TextColor.B:X2}{tn->TextColor.A:X2} " +
                        $"edge={tn->EdgeColor.R:X2}{tn->EdgeColor.G:X2}{tn->EdgeColor.B:X2}{tn->EdgeColor.A:X2} text={text}";
            }
            else if (node->Type == NodeType.NineGrid)
            {
                var ng = (AtkNineGridNode*)node;
                line += $" grid={ng->TopOffset},{ng->BottomOffset},{ng->LeftOffset},{ng->RightOffset}" +
                        $" color={node->Color.R:X2}{node->Color.G:X2}{node->Color.B:X2}{node->Color.A:X2}" +
                        $" add={node->AddRed},{node->AddGreen},{node->AddBlue} mul={node->MultiplyRed},{node->MultiplyGreen},{node->MultiplyBlue}" +
                        DescribePart(ng->PartsList, ng->PartId);
            }
            else if (node->Type == NodeType.Image)
            {
                var img = (AtkImageNode*)node;
                line += $" color={node->Color.R:X2}{node->Color.G:X2}{node->Color.B:X2}{node->Color.A:X2}" +
                        DescribePart(img->PartsList, img->PartId);
            }

            lines.Add(line);

            if ((int)node->Type >= 1000)
            {
                var component = ((AtkComponentNode*)node)->Component;
                if (component != null)
                    DumpNodes(&component->UldManager, depth + 1, lines);
            }
        }
    }

    // The texture and the piece of it a picture node shows (for copying the game's artwork).
    private static string DescribePart(AtkUldPartsList* parts, uint partId)
    {
        try
        {
            if (parts == null || partId >= parts->PartCount) return " part=none";

            var part = &parts->Parts[partId];
            var path = "?";
            var asset = part->UldAsset;
            if (asset != null && asset->AtkTexture.Resource != null &&
                asset->AtkTexture.Resource->TexFileResourceHandle != null)
            {
                path = asset->AtkTexture.Resource->TexFileResourceHandle->ResourceHandle.FileName.ToString();
            }

            return $" part={partId} uv={part->U},{part->V} {part->Width}x{part->Height} tex={path}";
        }
        catch
        {
            return " part=?";
        }
    }

    /// <summary>Forgets all measured layouts so every visible text is measured (and logged) again.</summary>
    public void ClearLayouts() => layouts.Clear();

    /// <summary>Walks one window's nodes and queues furigana for every text node with kanji.</summary>
    public void Collect(string addonName, AtkUnitBase* addon)
    {
        // Tooltip spacing first, so the furigana below is laid out on the final geometry.
        var t0 = FrameStats.Start();
        roomy.Apply(addonName, addon);
        FrameStats.Stop(FrameStats.Part.Tooltips, t0);

        if (!config.InlineEnabled) return;

        var t1 = FrameStats.Start();
        try
        {
            CollectWindow(addonName, addon);
        }
        finally
        {
            FrameStats.Stop(FrameStats.Part.Overlay, t1);
        }
    }

    private void CollectWindow(string addonName, AtkUnitBase* addon)
    {
        var manager = &addon->UldManager;

        // Safety net in case the ImGui pass is not running (it normally empties these every frame).
        if (rubies.Count > 6000)
        {
            rubies.Clear();
            boxes.Clear();
        }

        // Switching measurement logging on re-measures everything, so already open windows get logged.
        if (config.LogMeasurements != lastLogMeasurements)
        {
            lastLogMeasurements = config.LogMeasurements;
            loggedAddons.Clear();
            layouts.Clear();
        }

        currentAddon = addonName;
        currentStackKey = RegisterWindow(addonName, addon);

        if (dumpTarget != null && string.Equals(dumpTarget, addonName, StringComparison.Ordinal))
        {
            dumpTarget = null;
            try
            {
                DumpWindow(addonName, addon);
            }
            catch (Exception ex)
            {
                Plugin.Log.Error(ex, "[Furigana] window dump failed");
            }
        }

        windowClipActive = false;
        if (ClipToWindow.Contains(addonName) && addon->RootNode != null)
        {
            var root = addon->RootNode;
            var rootScale = NodeGeometry.Scale(root);
            var inset = 8f * rootScale.X; // keep out of the window frame
            windowClipMin = new Vector2(root->ScreenX, root->ScreenY) + new Vector2(inset);
            windowClipMax = new Vector2(root->ScreenX + root->Width * rootScale.X,
                                        root->ScreenY + root->Height * rootScale.Y) - new Vector2(inset);
            windowClipActive = true;
        }

        if (config.LogMeasurements && loggedAddons.Add(addonName))
            Plugin.Log.Information("[Furigana] collecting text from window {Name}", addonName);

        Walk(manager, 0);
    }

    // Remembers where this window is on screen and how far forward it sits, so readings behind a
    // window that covers them can be hidden when everything is drawn.
    private int RegisterWindow(string name, AtkUnitBase* addon)
    {
        var layer = (int)addon->DepthLayer;
        var order = (int)(ushort)addon->DrawOrderIndex;
        var rect = new WindowRect(name, layer, order, Vector2.Zero, Vector2.Zero);

        var root = addon->RootNode;
        if (root != null && windows.Count < 300 && NodeGeometry.Alpha(root) > 0.3f)
        {
            var scale = NodeGeometry.Scale(root);
            var min = new Vector2(root->ScreenX, root->ScreenY);
            var max = min + new Vector2(root->Width * scale.X, root->Height * scale.Y);
            windows.Add(rect with { Min = min, Max = max });
        }

        return rect.StackKey;
    }

    private void Walk(AtkUldManager* manager, int depth)
    {
        for (var i = 0; i < manager->NodeListCount; i++)
        {
            var node = manager->NodeList[i];
            if (node == null) continue;
            if ((node->NodeFlags & NodeFlags.Visible) == 0) continue;

            if (node->Type == NodeType.Text)
            {
                FrameStats.CountTextNode();
                ProcessText((AtkTextNode*)node);
            }
            else if ((int)node->Type >= 1000 && depth < 8)
            {
                var component = ((AtkComponentNode*)node)->Component;
                if (component != null)
                    Walk(&component->UldManager, depth + 1);
            }
        }
    }

    private void ProcessText(AtkTextNode* tn)
    {
        var node = (AtkResNode*)tn;

        var raw = tn->NodeText.ToString();
        if (raw.Length == 0) return;

        if (!textCache.TryGetValue(raw, out var info))
        {
            if (textCache.Count > 4000) textCache.Clear();
            // Read from the bytes: the colour values inside the text do not survive conversion to a string.
            var clean = ColoredText.Clean(tn->NodeText.AsSpan(), out var colors, out var edges);
            info = new TextInfo(clean, TextUtil.HasKanji(clean), colors, edges);
            textCache[raw] = info;
        }

        if (!info.HasKanji) return;

        var text = info.Clean;
        if (text.Length > MaxTextLength) return;
        if (!NodeGeometry.IsEffectivelyVisible(node)) return;

        // Readings are worked out on a background thread. Until they are ready, draw nothing.
        if (!furigana.TryGetCached(text, out var tokens))
        {
            furigana.Request(text);
            return;
        }

        if (tokens.Length == 0) return;

        if (!spanCache.TryGetValue(tokens, out var spans))
        {
            spans = BuildSpans(tokens, text);
            spanCache.Add(tokens, spans);
        }

        if (spans.Length == 0) return;

        var scale = NodeGeometry.Scale(node);
        var alpha = NodeGeometry.Alpha(node);
        if (scale.X < 0.05f || scale.Y < 0.05f || alpha < 0.05f) return;

        // Where each character sits. Measured once, then reused every frame.
        // The game draws text at the font size times the window's scale. Glyph widths are whole pixels at
        // that size, so measuring at the node's own size and scaling up drifts along a line.
        var px = (byte)Math.Clamp((int)Math.Round(tn->FontSize * scale.X), 1, 255);

        var key = new LayoutKey(text, tn->FontSize, tn->CharSpacing, tn->LineSpacing, (int)node->Width, px);
        if (!layouts.TryGetValue(key, out var layout))
        {
            if (layouts.Count > 1500) layouts.Clear();
            layout = BuildLayout(tn, text, px, scale.X);
            layouts[key] = layout;
        }

        // Colors: the node's own colours, unless a colour code inside the text colours that word.
        var nodeColor = Pack(tn->TextColor.R, tn->TextColor.G, tn->TextColor.B, tn->TextColor.A);
        var nodeEdge = Pack(tn->EdgeColor.R, tn->EdgeColor.G, tn->EdgeColor.B, tn->EdgeColor.A);
        var (color, edge) = ReadingColors(nodeColor, nodeEdge, alpha);

        // Sizes on screen: the measured size in the node's own units times the real scale.
        var emPx = layout.Em * scale.X;
        var rubyPx = roomy.IsManaged(node)
            ? roomy.RubyPx(emPx)
            : Math.Max(config.InlineMinSize, emPx * RubyRatio);

        // The block is (lines - 1) * line spacing + one line, so the pitch comes from the block, not block / lines.
        var oneLineLocal = layout.OneLine > 0f ? layout.OneLine : layout.Em * 1.3f;
        var blockLocal = layout.BlockHeight > 0f ? layout.BlockHeight : oneLineLocal * layout.LineCount;
        var pitchLocal = layout.LineCount > 1
            ? Math.Max(oneLineLocal * 0.5f, (blockLocal - oneLineLocal) / (layout.LineCount - 1))
            : oneLineLocal;
        var pitchPx = pitchLocal * scale.Y; // distance from one line to the next
        var glyphInsetPx = Math.Max(0f, (oneLineLocal * scale.Y - emPx) * 0.5f);
        var totalH = blockLocal * scale.Y;

        var nodePos = new Vector2(node->ScreenX, node->ScreenY);
        var nodeW = node->Width * scale.X;
        var nodeH = node->Height * scale.Y;

        // Scrolling lists clip their rows. Rows scrolled out of view get no furigana. The clip area
        // is widened a little so a reading sitting just above the top row is not cut off.
        var hasClip = NodeGeometry.TryGetClip(node, out var clipMin, out var clipMax);
        if (hasClip)
        {
            var pad = rubyPx * 1.2f;
            clipMin -= new Vector2(pad);
            clipMax += new Vector2(pad);

            if (nodePos.X > clipMax.X || nodePos.Y > clipMax.Y ||
                nodePos.X + nodeW < clipMin.X || nodePos.Y + nodeH < clipMin.Y)
                return;
        }

        if (windowClipActive)
        {
            if (hasClip)
            {
                clipMin = Vector2.Max(clipMin, windowClipMin);
                clipMax = Vector2.Min(clipMax, windowClipMax);
            }
            else
            {
                hasClip = true;
                clipMin = windowClipMin;
                clipMax = windowClipMax;
            }

            if (nodePos.X > clipMax.X || nodePos.Y > clipMax.Y ||
                nodePos.X + nodeW < clipMin.X || nodePos.Y + nodeH < clipMin.Y)
                return;
        }

        // Alignment inside the node. The low 4 bits of AlignmentFontType hold the alignment:
        // 0..8 is a 3x3 grid (top/middle/bottom rows, left/center/right columns).
        var align = tn->AlignmentFontType & 0x0F;
        var horizontal = align <= 8 ? align % 3 : 0;
        var vertical = align <= 8 ? align / 3 : 0;

        var top = vertical == 1 ? nodePos.Y + (nodeH - totalH) / 2f
            : vertical == 2 ? nodePos.Y + nodeH - totalH
            : nodePos.Y;

        if (config.ShowInlineBoxes)
        {
            var label = $"{currentAddon} f{tn->FontSize} em{layout.Em:0.#}";
            boxes.Add(new BoxItem(nodePos, nodePos + new Vector2(nodeW, nodeH), Pack(255, 160, 40, 220), label));
        }

        // One reading per kanji word, centered above it. A word that wraps onto the next line
        // gets its reading split between the lines.
        var groupBase = nextGroup;
        nextGroup += layout.LineCount;

        var n = text.Length;
        foreach (var span in spans)
        {
            var s0 = span.Start;
            var e0 = Math.Min(span.Start + span.Length, n);
            if (s0 >= e0) continue;

            var i = s0;
            while (i < e0)
            {
                var ln = layout.Line[i];
                var j = i;
                while (j < e0 && layout.Line[j] == ln) j++;

                var left = layout.X[i] * scale.X;
                var right = (layout.X[j - 1] + layout.Adv[j - 1]) * scale.X;

                var reading = span.Ruby;
                if (i != s0 || j != e0)
                {
                    var total = e0 - s0;
                    var a1 = (int)Math.Round(span.Ruby.Length * (double)(i - s0) / total);
                    var b1 = (int)Math.Round(span.Ruby.Length * (double)(j - s0) / total);
                    reading = span.Ruby.Substring(a1, Math.Max(0, b1 - a1));
                }

                if (reading.Length > 0)
                {
                    var lw = layout.LineWidth[ln] * scale.X;
                    var lineLeft = horizontal == 1 ? nodePos.X + (nodeW - lw) / 2f
                        : horizontal == 2 ? nodePos.X + nodeW - lw
                        : nodePos.X;

                    var glyphTop = top + ln * pitchPx + glyphInsetPx;
                    var y = (roomy.IsManaged(node)
                        ? glyphTop - rubyPx * FuriganaTooltips.RubyLift - FuriganaTooltips.RubyLiftPx
                        : glyphTop - rubyPx * 1.05f) + config.InlineVerticalOffset * emPx;
                    var centerX = lineLeft + (left + right) / 2f;

                    var spanColor = color;
                    var spanEdge = edge;
                    if (config.InlineMatchColors && (info.Colors != null || info.Edges != null) && i < text.Length)
                    {
                        var fgCode = info.Colors?[i] ?? 0u;
                        var edgeCode = info.Edges?[i] ?? 0u;
                        if (fgCode != 0 || edgeCode != 0)
                        {
                            (spanColor, spanEdge) = ReadingColors(
                                fgCode != 0 ? fgCode : nodeColor, edgeCode != 0 ? edgeCode : nodeEdge, alpha);
                        }
                    }

                    rubies.Add(new RubyItem(
                        reading, centerX, y, rubyPx, spanColor, spanEdge, groupBase + ln, hasClip, clipMin, clipMax, currentStackKey));

                    if (config.ShowInlineBoxes)
                    {
                        boxes.Add(new BoxItem(
                            new Vector2(lineLeft + left, glyphTop),
                            new Vector2(lineLeft + right, glyphTop + emPx),
                            Pack(80, 255, 120, 220),
                            null));
                    }
                }

                i = j;
            }
        }

        if (config.WordMeanings && mouseFree)
        {
            // How far the top of the reading sits above the top of the characters (see the ruby placement above).
            var rubyAbove = (roomy.IsManaged(node)
                ? rubyPx * FuriganaTooltips.RubyLift + FuriganaTooltips.RubyLiftPx
                : rubyPx * 1.05f) - config.InlineVerticalOffset * emPx;

            FindHoveredWord(tokens, text, layout, scale, top, pitchPx, horizontal, nodePos, nodeW, nodeH,
                hasClip, clipMin, clipMax, glyphInsetPx, emPx, rubyAbove);
        }
    }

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

    // Asks the game how wide each character is, using the node's own font. Lines break where the
    // game breaks them: on new lines, and where its own layout wraps the text.
    private TextLayout BuildLayout(AtkTextNode* tn, string text, byte px, float scaleX)
    {
        var n = text.Length;
        var layout = new TextLayout(n);

        // A full-width character gives the size of one "em" and the height of a single line.
        Measure(tn, "国", 0, 1, out var emW, out var emH);
        var em = emW > 0 ? (float)emW : Math.Max(1f, (float)tn->FontSize);
        var oneLine = emH > 0 ? (float)emH : em;
        layout.Em = em;
        layout.OneLine = oneLine;

        var lineWidths = new List<float>();
        var lineStart = 0;
        var line = 0;
        var prev = 0f; // width of the current line so far

        for (var i = 0; i < n; i++)
        {
            var c = text[i];
            if (c == '\n')
            {
                layout.X[i] = prev;
                layout.Adv[i] = 0f;
                layout.Line[i] = line;
                lineWidths.Add(prev);
                line++;
                lineStart = i + 1;
                prev = 0f;
                continue;
            }

            // Width of the line from its start up to and including this character.
            Measure(tn, text, lineStart, i - lineStart + 1, out var w, out var h);
            float width = w;

            // If the measured text got taller than one line, the game wrapped it: start a new line here.
            if (i > lineStart && h > oneLine * 1.4f && NoBreakBefore.IndexOf(c) < 0)
            {
                lineWidths.Add(prev);
                line++;
                lineStart = i;
                prev = 0f;

                Measure(tn, text, i, 1, out w, out h);
                width = w;
            }

            layout.X[i] = prev;
            layout.Adv[i] = Math.Max(0f, width - prev);
            layout.Line[i] = line;
            prev = width;
        }

        lineWidths.Add(prev);
        layout.LineWidth = lineWidths.ToArray();
        layout.LineCount = lineWidths.Count;

        // Height of the whole block as the game draws it (all lines, including line spacing).
        ushort bw = 0;
        ushort bh = 0;
        tn->GetTextDrawSize(&bw, &bh);
        layout.BlockHeight = bh;

        // Re-measure at the size the game really draws at (see ProcessText).
        if (scaleX > 0.01f)
            RemeasureAtPixelSize(tn, text, layout, px, scaleX);

        if (config.LogMeasurements)
        {
            try
            {
                LogLayout(tn, text, layout, bw, bh, px, scaleX);
            }
            catch (Exception ex)
            {
                Plugin.Log.Error(ex, "[Furigana] measurement logging failed");
            }
        }

        return layout;
    }

    // Measures every character again with the font temporarily set to the on-screen pixel size and the
    // node temporarily very wide (so the game does not wrap while measuring). Line breaks stay as the
    // first pass found them. Results are stored in the node's own units (pixels divided by scale), so the
    // rest of the code can keep multiplying by the scale.
    private void RemeasureAtPixelSize(AtkTextNode* tn, string text, TextLayout layout, byte px, float scaleX)
    {
        var node = (AtkResNode*)tn;
        var oldFont = tn->FontSize;
        var oldWidth = node->Width;
        var oldSpacing = tn->CharSpacing;

        // Whole-pixel glyph widths are rounded, and the rounding adds up along a line. Measuring at a much
        // larger size and dividing back down gives the widths without that rounding.
        // The exact drawn size is font size times scale (for example 16.2, not 16), so the big size is
        // chosen to be that exact size times a whole-number-free factor.
        var target = tn->FontSize * scaleX;
        var unrounded = target >= 1f;
        var f = unrounded ? 255f / target : 1f;
        var d = scaleX * f;

        try
        {
            tn->FontSize = unrounded ? (byte)255 : px;
            tn->CharSpacing = (byte)(sbyte)Math.Clamp((int)Math.Round((sbyte)oldSpacing * (double)f), -128, 127);
            node->Width = ushort.MaxValue;

            Measure(tn, "国", 0, 1, out var emW, out _);
            if (emW > 0) layout.Em = emW / d;

            var line = -1;
            var lineStart = 0;
            var prev = 0f;

            for (var i = 0; i < text.Length; i++)
            {
                if (text[i] == '\n') continue;

                if (layout.Line[i] != line)
                {
                    if (line >= 0) layout.LineWidth[line] = prev / d;
                    line = layout.Line[i];
                    lineStart = i;
                    prev = 0f;
                }

                Measure(tn, text, lineStart, i - lineStart + 1, out var w, out _);
                layout.X[i] = prev / d;
                layout.Adv[i] = Math.Max(0f, (w - prev) / d);
                prev = w;
            }

            if (line >= 0) layout.LineWidth[line] = prev / d;
        }
        finally
        {
            tn->FontSize = oldFont;
            tn->CharSpacing = oldSpacing;
            node->Width = oldWidth;
        }
    }

    // Debug: writes how the game measured this text to the Dalamud log (/xllog), so measuring can be
    // compared with what is actually drawn. Each character shows its width measured alone (single)
    // and the width it adds to the running line (prefix).
    private void LogLayout(AtkTextNode* tn, string text, TextLayout layout, ushort blockW, ushort blockH, byte px, float scaleX)
    {
        var sb = new StringBuilder();
        sb.Append($"[Furigana] measure {currentAddon} font={tn->FontSize} type={tn->AlignmentFontType >> 4} ");
        sb.Append($"scale={scaleX:0.###} px={px} charSp={tn->CharSpacing} nodeW={((AtkResNode*)tn)->Width} block={blockW}x{blockH} ");
        sb.Append($"lines=[{string.Join(",", layout.LineWidth)}] text={text.Replace('\n', '|')}\n");

        for (var i = 0; i < text.Length && i < 120; i++)
        {
            if (text[i] == '\n') continue;
            Measure(tn, text, i, 1, out var single, out _);
            sb.Append($"  {text[i]} single={single} prefix={layout.Adv[i]:0.#}\n");
        }

        Plugin.Log.Information("{Message}", sb.ToString());
    }

    // Measures a piece of text with this node's font settings.
    private void Measure(AtkTextNode* tn, string text, int start, int count, out ushort width, out ushort height)
    {
        var max = Encoding.UTF8.GetMaxByteCount(count) + 1;
        if (utf8.Length < max) utf8 = new byte[Math.Max(max, utf8.Length * 2)];

        var length = Encoding.UTF8.GetBytes(text, start, count, utf8, 0);
        utf8[length] = 0;

        ushort w = 0;
        ushort h = 0;
        fixed (byte* p = utf8)
        {
            tn->GetTextDrawSize(&w, &h, p);
        }

        width = w;
        height = h;
    }

    private readonly record struct Cluster(int Start, int Count, float Sum, float Width);

    private readonly List<Cluster> clusters = new();
    private float[] widths = new float[256];
    private float[] lefts = new float[256];

    // A reading is often wider than its kanji. Instead of pushing every neighbor to the right,
    // readings that collide are grouped and the group is centered on where its members wanted to
    // be, so the error is shared out evenly on both sides.
    private void SpreadReadings(float baseSize)
    {
        const float Gap = 1f;

        var count = rubies.Count;
        if (widths.Length < count)
        {
            widths = new float[count * 2];
            lefts = new float[count * 2];
        }

        for (var i = 0; i < count; i++)
            widths[i] = ImGui.CalcTextSize(rubies[i].Reading).X * rubies[i].Px / baseSize;

        var a = 0;
        while (a < count)
        {
            var b = a + 1;
            while (b < count && rubies[b].Group == rubies[a].Group) b++;

            clusters.Clear();
            for (var i = a; i < b; i++)
            {
                clusters.Add(new Cluster(i, 1, rubies[i].CenterX - widths[i] / 2f, widths[i]));

                while (clusters.Count > 1)
                {
                    var cur = clusters[^1];
                    var prev = clusters[^2];
                    var shift = prev.Width + Gap;

                    if (prev.Sum / prev.Count + shift <= cur.Sum / cur.Count) break;

                    clusters.RemoveAt(clusters.Count - 1);
                    clusters[^1] = new Cluster(
                        prev.Start,
                        prev.Count + cur.Count,
                        prev.Sum + cur.Sum - cur.Count * shift,
                        shift + cur.Width);
                }
            }

            foreach (var c in clusters)
            {
                var x = c.Sum / c.Count;
                for (var i = c.Start; i < c.Start + c.Count; i++)
                {
                    lefts[i] = x;
                    x += widths[i] + Gap;
                }
            }

            a = b;
        }
    }

    /// <summary>Paints everything collected this frame. Runs inside the ImGui pass.</summary>
    public void Draw()
    {
        // The mouse as seen this frame, used by the next frame's text pass to find the hovered word.
        var io = ImGui.GetIO();
        mouse = io.MousePos;
        mouseFree = !io.WantCaptureMouse && mouse.X > -1000f;

        var t0 = FrameStats.Start();
        try
        {
            DrawCollected();
        }
        finally
        {
            FrameStats.Stop(FrameStats.Part.Draw, t0);
            FrameStats.EndFrame();
        }
    }

    private void DrawCollected()
    {
        nextGroup = 0;
        FrameStats.CountReadings(rubies.Count);

        if (rubies.Count == 0 && boxes.Count == 0)
        {
            haveHover = false;
            windows.Clear();
            return;
        }

        var drawList = ImGui.GetBackgroundDrawList();
        var font = ImGui.GetFont();
        var baseSize = ImGui.GetFontSize();

        var viewport = ImGui.GetMainViewport().Size;
        SpreadReadings(baseSize);

        for (var idx = 0; idx < rubies.Count; idx++)
        {
            var r = rubies[idx];
            var width = widths[idx];
            var x = lefts[idx];

            if (IsCovered(r, x, width, viewport))
                continue;

            // Readings outside the area their list clips to are not drawn; ones half outside are cut.
            var clipped = false;
            if (r.HasClip)
            {
                if (x > r.ClipMax.X || x + width < r.ClipMin.X || r.Y > r.ClipMax.Y || r.Y + r.Px < r.ClipMin.Y)
                    continue;

                var inside = x >= r.ClipMin.X && x + width <= r.ClipMax.X &&
                             r.Y >= r.ClipMin.Y && r.Y + r.Px <= r.ClipMax.Y;
                if (!inside)
                {
                    drawList.PushClipRect(r.ClipMin, r.ClipMax, true);
                    clipped = true;
                }
            }

            var pos = new Vector2(x, r.Y);

            if (r.Edge != 0)
            {
                var o = Math.Max(1f, r.Px * 0.08f);
                foreach (var (dx, dy) in EdgeOffsets)
                    drawList.AddText(font, r.Px, pos + new Vector2(dx * o, dy * o), r.Edge, r.Reading);
            }

            drawList.AddText(font, r.Px, pos, r.Color, r.Reading);

            if (clipped) drawList.PopClipRect();
        }

        foreach (var b in boxes)
        {
            drawList.AddRect(b.Min, b.Max, b.Color);
            if (b.Label != null)
                drawList.AddText(b.Min + new Vector2(0f, -12f), b.Color, b.Label);
        }

        if (config.ShowInlineBoxes)
        {
            foreach (var w in windows)
            {
                if (!IsUsableOccluder(w, viewport)) continue;
                var color = Pack(90, 200, 255, 200);
                drawList.AddRect(w.Min, w.Max, color);
                drawList.AddText(w.Min + new Vector2(2f, 2f), color, $"{w.Name} L{w.Layer} o{w.Order}");
            }
        }

        DrawMeaning(viewport);

        windows.Clear();
        rubies.Clear();
        boxes.Clear();
    }

    // Tiny windows and ones that fill the whole screen (full-screen overlays) are not treated as
    // something that hides text behind them.
    private static bool IsUsableOccluder(WindowRect w, Vector2 viewport)
    {
        var size = w.Max - w.Min;
        if (size.X < 40f || size.Y < 24f) return false;
        if (size.X > viewport.X * 0.9f && size.Y > viewport.Y * 0.9f) return false;
        return true;
    }

    // A higher layer is in front. Inside the same layer a LOWER draw order is in front (seen in game:
    // the focused tab has the smallest number).
    private bool IsInFront(WindowRect w, int otherKey)
    {
        var otherLayer = otherKey >> 16;
        var otherOrder = otherKey & 0xFFFF;

        if (w.Layer != otherLayer) return w.Layer > otherLayer;
        if (w.Order == otherOrder) return false;

        return w.Order < otherOrder;
    }

    // A reading is hidden when its centre lies inside a window drawn in front of the one it belongs to.
    private bool IsCovered(RubyItem r, float x, float width, Vector2 viewport)
    {
        var cx = x + width / 2f;
        var cy = r.Y + r.Px / 2f;

        foreach (var w in windows)
        {
            if (!IsInFront(w, r.StackKey)) continue;
            if (cx < w.Min.X || cx > w.Max.X || cy < w.Min.Y || cy > w.Max.Y) continue;
            if (!IsUsableOccluder(w, viewport)) continue;
            return true;
        }

        return false;
    }

    // Turns the tokenizer output into "characters start..start+length get this reading".
    private static RubySpan[] BuildSpans(Token[] tokens, string text)
    {
        var list = new List<RubySpan>();
        var pos = 0;

        foreach (var t in tokens)
        {
            var surface = t.Surface;
            if (surface.Length == 0) continue;

            var start = text.IndexOf(surface, pos, StringComparison.Ordinal);
            if (start < 0) continue;

            pos = start + surface.Length;
            if (t.Ruby == null) continue;

            list.Add(new RubySpan(start + t.Prefix.Length, t.Body.Length, t.Ruby));
        }

        return list.ToArray();
    }

    // Text and outline colour of a reading, from the colours of the text under it (ImGui packed).
    private (uint Color, uint Edge) ReadingColors(uint textColor, uint edgeColor, float alpha)
    {
        if (!config.InlineMatchColors)
        {
            var a = (byte)Math.Clamp(255f * alpha, 0f, 255f);
            return (Pack(255, 255, 255, a), Pack(0, 0, 0, a));
        }

        byte R(uint v) => (byte)(v & 0xFF);
        byte G(uint v) => (byte)((v >> 8) & 0xFF);
        byte B(uint v) => (byte)((v >> 16) & 0xFF);
        byte A(uint v) => (byte)(v >> 24);

        var ta = (byte)Math.Clamp(A(textColor) * alpha, 0f, 255f);
        var color = Pack(R(textColor), G(textColor), B(textColor), ta);

        var ea = (byte)Math.Clamp(A(edgeColor) * alpha, 0f, 255f);
        var edge = ea == 0 ? 0u : Pack(R(edgeColor), G(edgeColor), B(edgeColor), ea);

        // Dark text (dialogue on parchment, for example) turns into a smudge when outlined at
        // this size, and text whose outline is about as bright as itself gains nothing from one.
        var textLum = (0.299f * R(textColor) + 0.587f * G(textColor) + 0.114f * B(textColor)) / 255f;
        var edgeLum = (0.299f * R(edgeColor) + 0.587f * G(edgeColor) + 0.114f * B(edgeColor)) / 255f;
        if (textLum < 0.4f || Math.Abs(textLum - edgeLum) < 0.25f)
            edge = 0u;

        return (color, edge);
    }

    private static uint Pack(byte r, byte g, byte b, byte a) =>
        ((uint)a << 24) | ((uint)b << 16) | ((uint)g << 8) | r;
}
