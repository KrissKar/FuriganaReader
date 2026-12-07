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
public sealed unsafe partial class FuriganaOverlay : IDisposable
{
    // Hidden: every kanji of the word is learned (Kanji List window), so no reading is drawn for it.
    private readonly record struct RubySpan(int Start, int Length, string Ruby, bool Hidden = false);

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
    private int knownVersion = -1;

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
    private static readonly HashSet<string> ClipToWindow = new(StringComparer.Ordinal) { "AreaMap", "TelepotTown" };

    // Windows that hold several separately clipped parts (the aetheryte window has a list and a map
    // side by side). Furigana is also clipped to the outermost component its text belongs to, so map
    // labels stay inside the map and list text inside the list.
    private static readonly HashSet<string> ClipToComponent = new(StringComparer.Ordinal) { "TelepotTown" };

    private bool componentClipActive;

    // Windows whose scrolling text area cuts readings exactly at the text's edge (the journal).
    private static readonly HashSet<string> ExactClip = new(StringComparer.Ordinal) { "JournalDetail" };

    private bool exactClipActive;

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

        componentClipActive = ClipToComponent.Contains(addonName);
        exactClipActive = ExactClip.Contains(addonName);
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

    // One reusable set per nesting level, holding the row renderers a list is actually using.
    private readonly HashSet<nint>?[] activeRows = new HashSet<nint>?[9];

    private void Walk(AtkUldManager* manager, int depth, HashSet<nint>? usedRows = null)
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
                if (component == null) continue;

                // A list keeps spare row renderers that still hold the text of a previous tab
                // and stay flagged visible. Only rows the list currently uses are read.
                if (usedRows != null && !usedRows.Contains((nint)component)
                    && component->GetComponentType() == ComponentType.ListItemRenderer)
                    continue;

                Walk(&component->UldManager, depth + 1, UsedRows(component, depth + 1));
            }
        }
    }

    // The row renderers a list or tree list is showing, or null when the component is not a list
    // (or the list reports nothing, in which case every row is read as before).
    private HashSet<nint>? UsedRows(AtkComponentBase* component, int depth)
    {
        var kind = component->GetComponentType();
        if (kind != ComponentType.List && kind != ComponentType.TreeList) return null;

        var set = activeRows[depth] ??= new HashSet<nint>();
        set.Clear();

        if (kind == ComponentType.TreeList)
        {
            var tree = (AtkComponentTreeList*)component;
            foreach (var item in tree->Items.AsSpan())
            {
                var entry = item.Value;
                if (entry != null && entry->Renderer != null)
                    set.Add((nint)entry->Renderer);
            }
        }
        else
        {
            var list = (AtkComponentList*)component;
            var count = Math.Min(list->ListLength, list->AllocatedItemRendererListLength);
            if (list->ItemRendererList != null)
                for (var i = 0; i < count; i++)
                {
                    var renderer = list->ItemRendererList[i].AtkComponentListItemRenderer;
                    if (renderer != null) set.Add((nint)renderer);
                }
        }

        return set.Count > 0 ? set : null;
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

        // In the native Kanji List only the example sentences get furigana (not tiles or titles).
        if (currentAddon == Native.KanjiListAddon.AddonName && !Native.KanjiListAddon.FuriganaNodes.Contains((nint)tn)) return;
        if (!NodeGeometry.IsEffectivelyVisible(node)) return;

        // Readings are worked out on a background thread. Until they are ready, draw nothing.
        if (!furigana.TryGetCached(text, out var tokens))
        {
            furigana.Request(text);
            return;
        }

        if (tokens.Length == 0) return;

        // Learning or unlearning a kanji changes which readings are hidden.
        if (knownVersion != Plugin.Known.Version)
        {
            spanCache.Clear();
            knownVersion = Plugin.Known.Version;
        }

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
        // is widened upwards a little so a reading sitting just above the top row is not cut off
        // (readings sit above their text, so the other edges stay exact). Windows in ExactClip cut
        // readings exactly where they cut their text.
        var hasClip = NodeGeometry.TryGetClip(node, out var clipMin, out var clipMax);

        // The real top edge of the clip, before the room added for readings. A line whose glyphs
        // are cut by it (scrolled partly or fully past the top) gets no reading, even though the
        // reading itself would land inside the widened area over the panel above the list. Only
        // lines shown whole may put their reading above the edge.
        var textClipTop = float.MinValue;
        if (NodeGeometry.TryGetListRect(node, out var listMin, out var listMax))
        {
            clipMin = hasClip ? Vector2.Max(clipMin, listMin) : listMin;
            clipMax = hasClip ? Vector2.Min(clipMax, listMax) : listMax;
            hasClip = true;
        }

        if (hasClip)
        {
            textClipTop = clipMin.Y;
            if (!exactClipActive)
                clipMin.Y -= rubyPx * 1.2f;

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

        if (componentClipActive && NodeGeometry.TryGetOuterComponentRect(node, out var compMin, out var compMax))
        {
            textClipTop = Math.Max(textClipTop, compMin.Y);
            compMin.Y -= rubyPx * 1.2f; // room for the reading above the first row
            if (hasClip)
            {
                clipMin = Vector2.Max(clipMin, compMin);
                clipMax = Vector2.Min(clipMax, compMax);
            }
            else
            {
                hasClip = true;
                clipMin = compMin;
                clipMax = compMax;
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
            if (span.Hidden) continue;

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

                var lineGlyphTop = top + ln * pitchPx + glyphInsetPx;
                if (reading.Length > 0 && lineGlyphTop + emPx * 0.15f >= textClipTop)
                {
                    var lw = layout.LineWidth[ln] * scale.X;
                    var lineLeft = horizontal == 1 ? nodePos.X + (nodeW - lw) / 2f
                        : horizontal == 2 ? nodePos.X + nodeW - lw
                        : nodePos.X;

                    var glyphTop = lineGlyphTop;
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

    // Turns the tokenizer output into "characters start..start+length get this reading".
    private static RubySpan[] BuildSpans(Token[] tokens, string text)
    {
        var list = new List<RubySpan>();
        var pos = 0;
        var hidden = Plugin.Known.HiddenTokens(tokens);

        for (var k = 0; k < tokens.Length; k++)
        {
            var t = tokens[k];
            var surface = t.Surface;
            if (surface.Length == 0) continue;

            var start = text.IndexOf(surface, pos, StringComparison.Ordinal);
            if (start < 0) continue;

            pos = start + surface.Length;
            if (t.Ruby == null) continue;

            list.Add(new RubySpan(start + t.Prefix.Length, t.Body.Length, t.Ruby, hidden?[k] ?? false));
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
