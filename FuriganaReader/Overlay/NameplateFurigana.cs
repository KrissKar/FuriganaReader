using System;
using System.Collections.Generic;
using System.Text;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using FFXIVClientStructs.FFXIV.Client.System.Memory;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using FuriganaReader.Core;

namespace FuriganaReader.Overlay;

/// <summary>
/// Furigana on the name billboards above characters. Unlike the rest of the plugin this does not
/// draw with ImGui: it adds small text nodes of our own to each nameplate, so the game draws the
/// readings together with the name (hidden by objects in front, scaled and faded with it).
///
/// Each kanji word of a name gets its own node, centred above that word. The nodes hang under the
/// name node, so their positions are in the name's own units and follow it everywhere.
/// Every node created here is removed again when the plugin unloads, when the feature is turned
/// off, or when the game closes the nameplate window.
/// </summary>
public sealed unsafe class NameplateFurigana : IDisposable
{
    private const string AddonName = "NamePlate";

    // Our node ids: an unusual base so they never clash with the game's own ids.
    private const uint NodeIdBase = 0x46520000;

    // Most kanji words a single name gets readings for.
    private const int MaxReadings = 8;

    // Reading size compared to the name.
    private const float RubyRatio = 0.55f;

    // CenterX: middle of the word. GlyphTop: top of the word's characters. Both in the name node's units.
    private readonly record struct Placement(string Reading, float CenterX, float GlyphTop);

    private sealed class Slot
    {
        public readonly List<nint> Nodes = new(); // our text nodes: the first is the name's child, the rest its siblings
        public readonly List<string> Texts = new();
        public AtkTextNode* Parent;               // the name node they hang under
        public int SourceHash;
        public Placement[] Placements = Array.Empty<Placement>();
        public bool Ready;
    }

    private readonly FuriganaService furigana;
    private readonly Configuration config;
    private Slot[] slots = Array.Empty<Slot>();
    private AddonNamePlate* attachedAddon;
    private byte[] utf8 = new byte[256];

    public NameplateFurigana(FuriganaService furigana, Configuration config)
    {
        this.furigana = furigana;
        this.config = config;

        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostUpdate, AddonName, OnPostUpdate);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, AddonName, OnPreFinalize);
    }

    public void Dispose()
    {
        Plugin.AddonLifecycle.UnregisterListener(OnPostUpdate);
        Plugin.AddonLifecycle.UnregisterListener(OnPreFinalize);
        RemoveAll();
    }

    private void OnPreFinalize(AddonEvent type, AddonArgs args) => RemoveAll();

    private void OnPostUpdate(AddonEvent type, AddonArgs args)
    {
        try
        {
            var addon = (AddonNamePlate*)args.Addon.Address;
            if (addon == null) return;

            if (!config.NameplateFurigana || !config.InlineEnabled)
            {
                RemoveAll();
                return;
            }

            if (attachedAddon != null && attachedAddon != addon) RemoveAll();
            attachedAddon = addon;

            var count = AddonNamePlate.NumNamePlateObjects;
            if (slots.Length != count)
            {
                RemoveAll();
                slots = new Slot[count];
                for (var i = 0; i < count; i++) slots[i] = new Slot();
            }

            for (var i = 0; i < count; i++)
            {
                // One broken plate must not stop the others (or flood the log every frame).
                try
                {
                    UpdatePlate(addon, i);
                }
                catch (Exception ex)
                {
                    LogThrottled(ex);
                }
            }
        }
        catch (Exception ex)
        {
            LogThrottled(ex);
        }
    }

    private long lastErrorLog;

    private void LogThrottled(Exception ex)
    {
        var now = Environment.TickCount64;
        if (now - lastErrorLog < 10_000) return;
        lastErrorLog = now;
        Plugin.Log.Error(ex, "[Furigana] nameplate update failed");
    }

    private void UpdatePlate(AddonNamePlate* addon, int index)
    {
        var slot = slots[index];
        ref var plate = ref addon->NamePlateObjectArray[index];
        var name = plate.NameText;

        // The game reuses plates for other characters. If our nodes hang somewhere else now, or the
        // game has taken them off, start over for this plate.
        if (slot.Nodes.Count > 0 &&
            (name == null || slot.Parent != name || ((AtkResNode*)name)->ChildNode != (AtkResNode*)slot.Nodes[0]))
        {
            Remove(slot);
            RefreshDrawList(addon, index);
        }

        // Right after logging in or changing zones some plates are not built yet: the game's own
        // visibility check would read a missing node, so check for it first.
        if (plate.RootComponentNode == null || name == null || !plate.IsVisible)
        {
            HideFrom(slot, 0);
            return;
        }

        var hash = HashOf(name);
        if (!slot.Ready || hash != slot.SourceHash)
        {
            if (!Layout(name, slot, hash)) return; // reading not ready yet: try again next frame
        }

        var placements = slot.Placements;
        if (placements.Length == 0)
        {
            HideFrom(slot, 0);
            return;
        }

        // Enough nodes for every reading.
        if (slot.Nodes.Count < placements.Length)
        {
            if (slot.Nodes.Count == 0 && ((AtkResNode*)name)->ChildNode != null)
                return; // something else uses this spot: leave it alone

            var added = false;
            while (slot.Nodes.Count < placements.Length)
            {
                if (!AddNode(index, slot, name)) break;
                added = true;
            }

            if (added) RefreshDrawList(addon, index);
        }

        var changed = false;
        for (var k = 0; k < slot.Nodes.Count; k++)
        {
            var node = (AtkTextNode*)slot.Nodes[k];
            if (k >= placements.Length)
            {
                Hide(node);
                continue;
            }

            var p = placements[k];
            Style(name, node, p);

            if (slot.Texts[k] != p.Reading)
            {
                node->SetText(p.Reading);
                slot.Texts[k] = p.Reading;
                changed = true;
            }

            var res = (AtkResNode*)node;
            if (!res->IsVisible()) res->ToggleVisibility(true);
        }

        if (changed) plate.NeedsToBeBaked = true;
    }

    // Works out which readings the name gets and where each one is centred, in the name node's units.
    private bool Layout(AtkTextNode* name, Slot slot, int hash)
    {
        var text = ColoredText.Clean(name->NodeText.AsSpan(), out _, out _);
        if (!TextUtil.HasKanji(text))
        {
            slot.Placements = Array.Empty<Placement>();
            slot.SourceHash = hash;
            slot.Ready = true;
            return true;
        }

        if (!furigana.TryGetCached(text, out var tokens))
        {
            furigana.Request(text);
            return false;
        }

        var nameNode = (AtkResNode*)name;
        var align = name->AlignmentFontType & 0x0F;
        var horizontal = align <= 8 ? align % 3 : 0;
        var vertical = align <= 8 ? align / 3 : 0;

        // Same model as the main overlay: a block of text is (lines - 1) * pitch + one line, and the
        // node places the whole block by its alignment.
        Measure(name, "国", out var emW, out var emH);
        var em = emW > 0 ? (float)emW : name->FontSize;
        var oneLine = emH > 0 ? (float)emH : em;

        // Where each line starts, measured from the left of the node.
        var lineStarts = new List<int> { 0 };
        for (var c = 0; c < text.Length; c++)
            if (text[c] == '\n') lineStarts.Add(c + 1);

        var lineLeft = new float[lineStarts.Count];
        for (var l = 0; l < lineStarts.Count; l++)
        {
            var start = lineStarts[l];
            var end = l + 1 < lineStarts.Count ? lineStarts[l + 1] - 1 : text.Length;
            var width = MeasureWidth(name, text, start, end - start);
            lineLeft[l] = horizontal == 1 ? (nameNode->Width - width) / 2f
                : horizontal == 2 ? nameNode->Width - width
                : 0f;
        }

        Measure(name, text, out var blockW, out var blockH);
        var lines = lineStarts.Count;
        var block = blockH > 0 ? (float)blockH : oneLine * lines;
        var pitch = lines > 1 ? Math.Max(oneLine * 0.5f, (block - oneLine) / (lines - 1)) : oneLine;
        var top = vertical == 1 ? (nameNode->Height - block) / 2f
            : vertical == 2 ? nameNode->Height - block
            : 0f;
        var glyphInset = Math.Max(0f, (oneLine - em) / 2f);

        var list = new List<Placement>();
        var pos = 0;
        var hidden = Plugin.Known.HiddenTokens(tokens);
        for (var k = 0; k < tokens.Length; k++)
        {
            var t = tokens[k];
            var surface = t.Surface;
            if (surface.Length == 0) continue;

            var at = text.IndexOf(surface, pos, StringComparison.Ordinal);
            if (at < 0) continue;
            pos = at + surface.Length;
            if (t.Ruby == null || list.Count >= MaxReadings || (hidden?[k] ?? false)) continue;

            var start = at + t.Prefix.Length;
            var length = t.Body.Length;

            var line = 0;
            while (line + 1 < lineStarts.Count && lineStarts[line + 1] <= start) line++;
            var lineStart = lineStarts[line];

            // Right edge of the word = width of the line up to and including it. Measuring up to the
            // word's end avoids trailing spaces, which the game does not count.
            var right = MeasureWidth(name, text, lineStart, start + length - lineStart);
            var wordWidth = MeasureWidth(name, text, start, length);
            var center = lineLeft[line] + right - wordWidth / 2f;

            list.Add(new Placement(t.Ruby, center, top + line * pitch + glyphInset));
        }

        // Readings are often wider than their kanji. Ones that would touch are spread apart.
        var rubyEm = em * RubySize(name) / Math.Max(1f, name->FontSize);
        Spread(list, rubyEm);

        slot.Placements = list.ToArray();
        slot.SourceHash = hash;
        slot.Ready = true;

        if (config.LogMeasurements)
        {
            var sb = new StringBuilder();
            sb.Append($"[Furigana] nameplate text=\"{text.Replace("\n", "|")}\" align={name->AlignmentFontType & 0x0F} ");
            sb.Append($"font={name->FontSize} node={nameNode->Width}x{nameNode->Height} pos={nameNode->X},{nameNode->Y} ");
            sb.Append($"block={blockW}x{blockH} em={em}x{oneLine} lines={lines} top={top:0.#} pitch={pitch:0.#} widths=[");
            for (var l = 0; l < lines; l++) sb.Append(l == 0 ? "" : ",").Append(lineLeft[l].ToString("0.#"));
            sb.Append("] readings=");
            foreach (var p in slot.Placements) sb.Append($"{p.Reading}@{p.CenterX:0.#},{p.GlyphTop:0.#} ");
            Plugin.Log.Information(sb.ToString());
        }

        return true;
    }

    private static byte RubySize(AtkTextNode* name) =>
        (byte)Math.Clamp((int)Math.Round(name->FontSize * RubyRatio), 8, 255);

    // Same idea as the main overlay: readings on one line that collide are grouped, and each group
    // is centred on where its members wanted to be, so the shift is shared on both sides.
    private static void Spread(List<Placement> list, float rubyEm)
    {
        const float Gap = 2f;

        var i = 0;
        while (i < list.Count)
        {
            // One line at a time (placements are in reading order).
            var j = i + 1;
            while (j < list.Count && Math.Abs(list[j].GlyphTop - list[i].GlyphTop) < 0.5f) j++;

            var clusters = new List<(int Start, int Count, float Sum, float Width)>();
            for (var k = i; k < j; k++)
            {
                var w = list[k].Reading.Length * rubyEm;
                clusters.Add((k, 1, list[k].CenterX - w / 2f, w));

                while (clusters.Count > 1)
                {
                    var cur = clusters[^1];
                    var prev = clusters[^2];
                    var shift = prev.Width + Gap;
                    if (prev.Sum / prev.Count + shift <= cur.Sum / cur.Count) break;

                    clusters.RemoveAt(clusters.Count - 1);
                    clusters[^1] = (prev.Start, prev.Count + cur.Count, prev.Sum + cur.Sum - cur.Count * shift, shift + cur.Width);
                }
            }

            foreach (var cl in clusters)
            {
                var left = cl.Sum / cl.Count;
                for (var k = cl.Start; k < cl.Start + cl.Count; k++)
                {
                    var w = list[k].Reading.Length * rubyEm;
                    list[k] = list[k] with { CenterX = left + w / 2f };
                    left += w + Gap;
                }
            }

            i = j;
        }
    }

    // Size, colours, font and position of one reading. Called every frame, because the game changes
    // the name's look for targets, distance and so on.
    private void Style(AtkTextNode* name, AtkTextNode* node, Placement p)
    {
        var nameNode = (AtkResNode*)name;
        var res = (AtkResNode*)node;

        var size = RubySize(name);
        if (node->FontSize != size) node->FontSize = size;

        node->TextColor = name->TextColor;
        node->EdgeColor = name->EdgeColor;
        node->TextFlags = name->TextFlags;
        node->AlignmentFontType = (byte)((name->AlignmentFontType & 0xF0) | 7); // bottom centre

        // A box centred on the word, its bottom just above the word's line.
        var width = (ushort)Math.Max(32, size * (p.Reading.Length + 2)); // wide enough for the whole reading
        var height = (ushort)(size + 4);
        if (res->Width != width) res->SetWidth(width);
        if (res->Height != height) res->SetHeight(height);

        // The reading's bottom sits a little above the top of the word's characters.
        var x = p.CenterX - width / 2f;
        var y = p.GlyphTop - height + size * 0.1f + config.InlineVerticalOffset * name->FontSize;

        // The first node hangs under the name; the others are its siblings, so all share the name's units.
        res->SetPositionFloat(x, y);

        // Same depth behaviour as the name, so objects in front hide it too.
        var depthFlag = nameNode->NodeFlags & NodeFlags.UseDepthBasedPriority;
        res->NodeFlags = (res->NodeFlags & ~NodeFlags.UseDepthBasedPriority) | depthFlag;
        res->Color.A = 255;
    }

    private bool AddNode(int plateIndex, Slot slot, AtkTextNode* name)
    {
        var node = IMemorySpace.GetUISpace()->Create<AtkTextNode>();
        if (node == null) return false;

        var res = (AtkResNode*)node;
        res->Type = NodeType.Text;
        res->NodeId = NodeIdBase + (uint)(plateIndex * MaxReadings + slot.Nodes.Count);
        res->NodeFlags = NodeFlags.AnchorLeft | NodeFlags.AnchorTop | NodeFlags.Visible | NodeFlags.Enabled;
        res->DrawFlags = 0;
        res->Color.A = 255;
        res->ScaleX = 1f;
        res->ScaleY = 1f;
        node->LineSpacing = 0;
        node->CharSpacing = 0;
        node->SetText(string.Empty);

        var nameNode = (AtkResNode*)name;
        res->ParentNode = nameNode;
        res->NextSiblingNode = null;
        res->PrevSiblingNode = null;

        if (slot.Nodes.Count == 0)
        {
            nameNode->ChildNode = res;
        }
        else
        {
            // The game walks children from ChildNode through PrevSiblingNode.
            var last = (AtkResNode*)slot.Nodes[^1];
            last->PrevSiblingNode = res;
            res->NextSiblingNode = last;
        }

        nameNode->ChildCount = (ushort)(slot.Nodes.Count + 1);

        slot.Nodes.Add((nint)node);
        slot.Texts.Add(string.Empty);
        slot.Parent = name;
        return true;
    }

    private static void Hide(AtkTextNode* node)
    {
        var res = (AtkResNode*)node;
        if (res->IsVisible()) res->ToggleVisibility(false);
    }

    private static void HideFrom(Slot slot, int first)
    {
        for (var k = first; k < slot.Nodes.Count; k++)
            Hide((AtkTextNode*)slot.Nodes[k]);
    }

    private static void Remove(Slot slot)
    {
        var parent = (AtkResNode*)slot.Parent;

        // Only unhook from the name node if it still points at our first node.
        if (parent != null && slot.Nodes.Count > 0 && parent->ChildNode == (AtkResNode*)slot.Nodes[0])
        {
            parent->ChildNode = null;
            parent->ChildCount = 0;
        }

        foreach (var ptr in slot.Nodes)
        {
            var res = (AtkResNode*)ptr;
            res->ParentNode = null;
            res->PrevSiblingNode = null;
            res->NextSiblingNode = null;
            res->Destroy(true);
        }

        slot.Nodes.Clear();
        slot.Texts.Clear();
        slot.Parent = null;
        slot.SourceHash = 0;
        slot.Placements = Array.Empty<Placement>();
        slot.Ready = false;
    }

    private void RemoveAll()
    {
        var addon = attachedAddon;
        for (var i = 0; i < slots.Length; i++)
        {
            if (slots[i].Nodes.Count == 0) continue;
            Remove(slots[i]);
            if (addon != null) RefreshDrawList(addon, i);
        }

        attachedAddon = null;
    }

    // The game draws a component from a list it builds once. After adding or removing a node,
    // that list has to be rebuilt so the change shows up.
    private static void RefreshDrawList(AddonNamePlate* addon, int index)
    {
        ref var plate = ref addon->NamePlateObjectArray[index];
        var component = plate.RootComponentNode;
        if (component != null && component->Component != null)
            component->Component->UldManager.UpdateDrawNodeList();

        addon->AtkUnitBase.UldManager.UpdateDrawNodeList();
        plate.NeedsToBeBaked = true;
    }

    private static int HashOf(AtkTextNode* name)
    {
        var h = new HashCode();
        h.AddBytes(name->NodeText.AsSpan());
        h.Add(name->FontSize);
        h.Add(((AtkResNode*)name)->Width);
        h.Add(name->AlignmentFontType);
        h.Add(Plugin.Known.Version); // learning a kanji can hide readings
        return h.ToHashCode();
    }

    private float MeasureWidth(AtkTextNode* tn, string text, int start, int count)
    {
        if (count <= 0) return 0f;
        Measure(tn, text.Substring(start, count), out var w, out _);
        return w;
    }

    // Asks the game how big a piece of text is in this node's font.
    private void Measure(AtkTextNode* tn, string text, out ushort width, out ushort height)
    {
        var max = Encoding.UTF8.GetMaxByteCount(text.Length) + 1;
        if (utf8.Length < max) utf8 = new byte[Math.Max(max, utf8.Length * 2)];

        var length = Encoding.UTF8.GetBytes(text, 0, text.Length, utf8, 0);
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
}
