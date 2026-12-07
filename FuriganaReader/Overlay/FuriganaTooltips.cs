using System;
using System.Collections.Generic;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using FFXIVClientStructs.FFXIV.Client.Graphics.Kernel;
using FFXIVClientStructs.FFXIV.Component.GUI;
using FuriganaReader.Core;

namespace FuriganaReader.Overlay;

/// <summary>
/// Makes room for furigana inside tooltips. Every visible text node with kanji gets enough room
/// above its first line, and multi-line text gets a larger line spacing. Everything below moves
/// down by the added height and the tooltip window and its background grow by the same amount.
/// Nothing is created: only existing nodes are moved or resized.
///
/// The game lays tooltips out itself and resets positions when it refreshes them. So every change
/// is remembered and checked each frame. A change is only taken back while the node still holds
/// the value this code set, and the layout is then rebuilt from the game's own numbers.
/// </summary>
public sealed unsafe class FuriganaTooltips : IDisposable
{
    private sealed class State
    {
        public string Name = string.Empty;
        public bool Active;
        public int Signature;
        public readonly Dictionary<nint, (float After, float Delta)> MovedY = new();
        public readonly Dictionary<nint, (ushort After, float Delta)> Grown = new();
        public readonly Dictionary<nint, (byte Orig, byte Set)> Spacing = new();

        // Scrollbars whose range was lengthened (fixed-frame windows): original and new values.
        public readonly Dictionary<nint, (int OrigMax, int SetMax, short OrigOff, short SetOff)> Scroll = new();
        public readonly List<nint> Managed = new();

        // Keeping the tooltip on screen: only the root node is moved, never the window itself, so the
        // game's own position (and the HUD layout) is untouched. AfterY is where the root was put.
        public bool Pushed;
        public float AfterY;

        // Frame this tooltip was last drawn in (see OnFrameworkUpdate).
        public long LastDrawnFrame;
    }

    private sealed class Target
    {
        public nint Ptr;
        public float RootY;
        public float BaseH;
        public float TextH;   // height of the text itself (the node is often taller)
        public float Pad;
        public float Growth;
        public ushort NewH;
        public byte Orig;
        public byte Set;
    }

    private sealed class Group
    {
        public float Top;
        public float Bottom;
        public float Pad;
        public float Growth;
        public float Extra => Pad + Growth;
        public readonly List<nint> Members = new();

        // Fixed-frame windows: the clipping viewport the texts sit in. Only nodes inside it move.
        public nint Container;
    }

    private struct Entry
    {
        public AtkResNode* Node;
        public AtkResNode* Parent;
        public float RootY;
        public float RootX;
    }

    private static readonly string[] WindowNames = { "ActionDetail", "ItemDetail", "_ToDoList", "JournalDetail" };

    // Windows that only get room between the lines of text that wraps onto more than one line:
    // nothing is added above single lines, readings keep their normal size, and the window is not
    // moved (the quest tracker sits where the HUD layout puts it). Their entries are components, so
    // texts inside components are included.
    private static readonly HashSet<string> LinesOnly = new(StringComparer.Ordinal) { "_ToDoList", "JournalDetail" };

    // Windows with a fixed frame and a scrolling area inside (the journal): the window keeps its size,
    // and the containers between the text and the scrolling viewport grow instead, so the added
    // height becomes part of what scrolls.
    // Component types whose texts are included in a window that otherwise only looks at its top level.
    // Item tooltips list the jobs that can use the item (暗黒騎士) inside type 1006 components.
    private static readonly Dictionary<string, HashSet<int>> ComponentsInside = new(StringComparer.Ordinal)
    {
        ["ItemDetail"] = new HashSet<int> { 1006 },
    };

    private static readonly HashSet<string> FixedFrame = new(StringComparer.Ordinal) { "JournalDetail" };

    private readonly Configuration config;
    private readonly Dictionary<nint, State> states = new();
    private readonly HashSet<nint> managed = new();

    public FuriganaTooltips(Configuration config)
    {
        this.config = config;

        // Before the game lays the tooltip out again, hand it the original line spacing so its
        // own layout works from known numbers.
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreSetup, WindowNames, OnPre);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreRefresh, WindowNames, OnPre);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreRequestedUpdate, WindowNames, OnPre);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, WindowNames, OnFinalize);

        // When a tooltip goes away it is hidden, not destroyed, and the game keeps its last position as
        // the place the next one appears (and as its HUD layout position). So a tooltip this code pushed
        // up goes back to where the game put it before it hides.
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreHide, WindowNames, OnPre);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreClose, WindowNames, OnPre);

        // The game does not always hide tooltips through those events, so every frame a tooltip that
        // is no longer drawn is also put back.
        Plugin.Framework.Update += OnFrameworkUpdate;
    }

    private long frame;

    private void OnFrameworkUpdate(Dalamud.Plugin.Services.IFramework framework)
    {
        frame++;

        try
        {
            foreach (var (ptr, state) in states)
            {
                if (!state.Active && !state.Pushed) continue;

                var addon = (AtkUnitBase*)ptr;
                var drawnRecently = frame - state.LastDrawnFrame <= 2;
                if (addon->IsVisible && drawnRecently) continue;

                Undo(state);
                state.Signature = 0;
                RestorePosition(addon, state);
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "[Furigana] could not restore hidden tooltip");
        }
    }

    public void Dispose()
    {
        Plugin.Framework.Update -= OnFrameworkUpdate;
        Plugin.AddonLifecycle.UnregisterListener(OnPre);
        Plugin.AddonLifecycle.UnregisterListener(OnFinalize);

        // Put every tooltip that is still open back the way the game made it.
        foreach (var (ptr, state) in states)
        {
            try
            {
                Undo(state);
                RestorePosition((AtkUnitBase*)ptr, state);
            }
            catch (Exception ex)
            {
                Plugin.Log.Error(ex, "[Furigana] could not restore tooltip");
            }
        }

        states.Clear();
        managed.Clear();
    }

    /// <summary>True for text nodes this class has made room for (they get larger furigana).</summary>
    public bool IsManaged(AtkResNode* node) => managed.Count > 0 && managed.Contains((nint)node);

    /// <summary>Size of the furigana, in pixels, for text of the given on-screen size inside a roomy tooltip.</summary>
    /// <summary>How far above the text the reading sits, as a multiple of the reading's size.</summary>
    public const float RubyLift = 1.2f;

    /// <summary>Tooltip furigana is this fraction of its text's size (never smaller than the furigana text size setting).</summary>
    private const float RubyRatio = 0.75f;

    /// <summary>Pixels added between tooltip lines (negative = tighter).</summary>
    private const float LineGap = -2f;

    /// <summary>Extra pixels between the reading and the text under it.</summary>
    public const float RubyLiftPx = 3f;

    public float RubyPx(float emPx) =>
        Math.Max(config.InlineMinSize, emPx * RubyRatio);

    // Before the game fills the tooltip with new content, hand it back exactly as the game made it:
    // original spacing, original sizes and its original position. Otherwise the game places the new
    // tooltip using the old, grown height. The layout is applied again after the game is done.
    private void OnPre(AddonEvent type, AddonArgs args)
    {
        try
        {
            var addon = (AtkUnitBase*)args.Addon.Address;
            if (addon == null || !states.TryGetValue((nint)addon, out var state)) return;

            // Just before the game rebuilds the window nothing has been reset yet, so every change is
            // taken back by exactly the amount it added, even where another plugin has changed the
            // value in between (PriceInsight shrinks the tooltip by its own text at this point).
            Undo(state, force: true);
            state.Signature = 0;
            RestorePosition(addon, state);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "[Furigana] roomy tooltip pre-update failed");
        }
    }

    // Puts the root node of a tooltip this code pushed up back on the window's own position.
    // Left alone if the game has moved the root since, because then the game's position is the right one.
    private static void RestorePosition(AtkUnitBase* addon, State state)
    {
        var root = addon->RootNode;
        if (state.Pushed && root != null && Math.Abs(root->GetYFloat() - state.AfterY) < 0.5f)
            root->SetYFloat(addon->Y);

        state.Pushed = false;
    }

    private void OnFinalize(AddonEvent type, AddonArgs args)
    {
        if (!states.Remove((nint)args.Addon.Address, out var state)) return;
        foreach (var p in state.Managed) managed.Remove(p);
    }

    /// <summary>Called every frame for each open window, on the game thread.</summary>
    public void Apply(string name, AtkUnitBase* addon)
    {
        if (Array.IndexOf(WindowNames, name) < 0) return;

        try
        {
            states.TryGetValue((nint)addon, out var state);
            if (state != null) state.LastDrawnFrame = frame;

            var enabled = config.FuriganaTooltips;
            if (!enabled && (state == null || !state.Active))
            {
                if (state != null && addon->RootNode != null) KeepOnScreen(addon, addon->RootNode, state);
                return;
            }

            var root = addon->RootNode;
            if (root == null) return;

            var found = new List<(nint Ptr, int Hash)>();
            if (enabled) Find(addon, name, found, LinesOnly.Contains(name));

            var h = new HashCode();
            h.Add(config.InlineMinSize);
            foreach (var (ptr, hash) in found)
            {
                h.Add(ptr);
                h.Add(hash);
            }

            var signature = h.ToHashCode();

            // Nothing changed since the last build: keep it (also when that build found nothing to do).
            if (enabled && state != null && state.Signature == signature && (!state.Active || Intact(state)))
            {
                KeepOnScreen(addon, root, state); // the game moves the tooltip each time something new is hovered
                return;
            }

            if (state == null)
            {
                state = new State { Name = name, LastDrawnFrame = frame };
                states[(nint)addon] = state;
            }

            Undo(state);

            if (enabled && found.Count > 0)
                Build(addon, root, state, found);

            state.Signature = signature;

            KeepOnScreen(addon, root, state);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "[Furigana] roomy tooltip failed");
        }
    }

    // All nodes of the window; with insideComponents also the nodes inside all its components,
    // otherwise only inside the component types listed for it (ComponentsInside).
    private static List<nint> AllNodes(AtkUnitBase* addon, string name, bool insideComponents)
    {
        var result = new List<nint>();
        ComponentsInside.TryGetValue(name, out var types);
        Gather(&addon->UldManager, insideComponents, types, result, 0);
        return result;
    }

    private static void Gather(AtkUldManager* manager, bool insideComponents, HashSet<int>? types, List<nint> result, int depth)
    {
        for (var i = 0; i < manager->NodeListCount; i++)
        {
            var n = manager->NodeList[i];
            if (n == null) continue;
            result.Add((nint)n);

            var type = (int)n->Type;
            if (type < 1000 || depth >= 6) continue;
            if (!insideComponents && (types == null || !types.Contains(type))) continue;

            var component = ((AtkComponentNode*)n)->Component;
            if (component != null) Gather(&component->UldManager, insideComponents, types, result, depth + 1);
        }
    }

    // Visible text with kanji, anywhere in the window.
    private static void Find(AtkUnitBase* addon, string name, List<(nint, int)> list, bool insideComponents)
    {
        foreach (var ptr in AllNodes(addon, name, insideComponents))
        {
            var n = (AtkResNode*)ptr;
            if (n->Type != NodeType.Text) continue;
            if (!NodeGeometry.IsEffectivelyVisible(n)) continue;

            var text = ((AtkTextNode*)n)->NodeText.ToString();
            if (text.Length == 0) continue;
            if (!TextUtil.HasKanji(TextUtil.Clean(text))) continue;

            list.Add(((nint)n, text.GetHashCode()));
        }
    }

    // Every node of the window with its position measured from the root (parent chain of local positions).
    private static void Collect(AtkUnitBase* addon, string name, AtkResNode* root, List<Entry> list, bool insideComponents)
    {
        foreach (var ptr in AllNodes(addon, name, insideComponents))
        {
            var n = (AtkResNode*)ptr;
            if (n == root) continue;
            if (!TryRootPosition(n, root, out var rootX, out var rootY)) continue;
            list.Add(new Entry { Node = n, Parent = n->ParentNode, RootY = rootY, RootX = rootX });
        }
    }

    // Position of a node measured from the window root (false when it does not hang under the root).
    private static bool TryRootPosition(AtkResNode* n, AtkResNode* root, out float rootX, out float rootY)
    {
        rootX = 0f;
        rootY = 0f;
        for (var p = n; p != null; p = p->ParentNode)
        {
            if (p == root) return true;
            rootY += p->GetYFloat();
            rootX += p->GetXFloat();
        }

        return false;
    }

    // True while everything is still the way this code left it.
    private static bool Intact(State state)
    {
        foreach (var (ptr, (after, _)) in state.MovedY)
            if (Math.Abs(((AtkResNode*)ptr)->GetYFloat() - after) > 0.5f) return false;

        foreach (var (ptr, (after, _)) in state.Grown)
            if (((AtkResNode*)ptr)->Height != after) return false;

        foreach (var (ptr, (_, set)) in state.Spacing)
            if (((AtkTextNode*)ptr)->LineSpacing != set) return false;

        foreach (var (ptr, v) in state.Scroll)
            if (((AtkComponentScrollBar*)ptr)->ScrollMaxPosition != v.SetMax) return false;

        return true;
    }

    // Takes back every change that is still in place. A value the game has already reset is left alone.
    // With force, every change is taken back by the amount it added, whatever the value is now (only
    // safe before the game rebuilds the window). Without it, values the game has already reset are kept.
    private void Undo(State state, bool force = false)
    {
        foreach (var (ptr, (after, delta)) in state.MovedY)
        {
            var n = (AtkResNode*)ptr;
            var y = n->GetYFloat();
            if (Math.Abs(y - after) < 0.5f) n->SetYFloat(after - delta);
            else if (force) n->SetYFloat(y - delta);
        }

        foreach (var (ptr, (after, delta)) in state.Grown)
        {
            var n = (AtkResNode*)ptr;
            if (n->Height == after || force)
                n->SetHeight((ushort)Math.Clamp(n->Height - delta, 0f, ushort.MaxValue));
        }

        foreach (var (ptr, (orig, set)) in state.Spacing)
        {
            var tn = (AtkTextNode*)ptr;
            if (tn->LineSpacing != set) continue;

            tn->LineSpacing = orig;
            ((AtkResNode*)tn)->IsDirty = true;
            ((AtkResNode*)tn)->DrawFlags |= 0x1;
        }

        foreach (var (ptr, v) in state.Scroll)
        {
            var sb = (AtkComponentScrollBar*)ptr;
            if (sb->ScrollMaxPosition == v.SetMax) sb->ScrollMaxPosition = v.OrigMax;
            if (sb->ContentNodeOffScreenLength == v.SetOff) sb->ContentNodeOffScreenLength = v.OrigOff;
            if (sb->ScrollPosition > sb->ScrollMaxPosition) sb->ScrollPosition = Math.Max(0, sb->ScrollMaxPosition);
        }

        foreach (var p in state.Managed) managed.Remove(p);

        state.Scroll.Clear();
        state.MovedY.Clear();
        state.Grown.Clear();
        state.Spacing.Clear();
        state.Managed.Clear();
        state.Active = false;
    }

    private void Build(AtkUnitBase* addon, AtkResNode* root, State state, List<(nint Ptr, int Hash)> found)
    {
        // The layout as the game made it (everything was undone just before).
        var entries = new List<Entry>();
        var linesOnly = LinesOnly.Contains(state.Name);
        Collect(addon, state.Name, root, entries, linesOnly);

        var rootYOf = new Dictionary<nint, float>();
        var rootXOf = new Dictionary<nint, float>();
        foreach (var e in entries)
        {
            rootYOf[(nint)e.Node] = e.RootY;
            rootXOf[(nint)e.Node] = e.RootX;
        }

        // Height of the visible content (text, pictures, lines), measured before anything is changed.
        // Used to find how much free space there already is above each text.
        var content = new List<(float Top, float Bottom, float Left, float Right)>();
        foreach (var e in entries)
        {
            var n = e.Node;
            if (!NodeGeometry.IsEffectivelyVisible(n)) continue;

            // Components (item icons, buttons) count as content. The window background does not.
            var isComponent = (int)n->Type >= 1000;
            if (isComponent && e.Parent == root && n->Width == root->Width && Math.Abs(n->GetYFloat()) < 0.5f) continue;

            float h;
            var left = e.RootX;
            var right = e.RootX + n->Width;
            if (isComponent)
            {
                h = n->Height;
            }
            else if (n->Type == NodeType.Text)
            {
                var t = (AtkTextNode*)n;
                if (t->NodeText.ToString().Length == 0) continue;
                ushort tw = 0, th = 0;
                t->GetTextDrawSize(&tw, &th);
                h = th;
                (left, right) = TextExtent(e.RootX, n->Width, tw, t->AlignmentFontType);
            }
            else if (n->Type == NodeType.Image || n->Type == NodeType.NineGrid || n->Type == NodeType.Counter)
            {
                h = n->Height;
            }
            else
            {
                continue;
            }

            if (h > 0.5f) content.Add((e.RootY, e.RootY + h, left, right));
        }

        // Measure every text with the game's spacing and with the roomy spacing.
        var targets = new List<Target>();
        foreach (var (ptr, _) in found)
        {
            if (!rootYOf.TryGetValue(ptr, out var rootY)) continue;

            var tn = (AtkTextNode*)ptr;
            var node = (AtkResNode*)tn;
            var orig = tn->LineSpacing;

            ushort w0 = 0, h0 = 0;
            tn->GetTextDrawSize(&w0, &h0);

            var scale = NodeGeometry.Scale(node);
            var sy = Math.Max(0.5f, scale.Y);
            var emPx = tn->FontSize * scale.X;

            // Lines-only windows keep the normal reading size and placement (see FuriganaOverlay).
            var ruby = linesOnly ? Math.Max(config.InlineMinSize, emPx * 0.62f) : RubyPx(emPx);
            var lift = linesOnly ? 1.05f * ruby + 1f : RubyLift * ruby + RubyLiftPx;

            // One line needs the text itself plus the reading above it.
            var need = (int)Math.Ceiling((emPx + lift + LineGap) / sy);
            var set = (byte)Math.Clamp(Math.Max((int)orig, need), 0, 255);

            tn->LineSpacing = set;
            ushort w1 = 0, h1 = 0;
            tn->GetTextDrawSize(&w1, &h1);

            var growth = Math.Max(0, h1 - h0);
            if (growth == 0)
            {
                tn->LineSpacing = orig; // single line: spacing does not matter
                set = orig;
                if (linesOnly) continue; // nothing to do for a single line here
            }

            var baseH = (float)node->Height;
            var newH = (ushort)Math.Clamp(Math.Max(baseH + growth, growth > 0 ? h1 : 0), 0f, ushort.MaxValue);

            targets.Add(new Target
            {
                Ptr = ptr,
                RootY = rootY,
                BaseH = baseH,
                TextH = Math.Max(1f, h0),
                Pad = linesOnly ? 0f : PadFor(content, rootY, h0, TextExtent(rootXOf[ptr], node->Width, w0, tn->AlignmentFontType), (lift - 2f + LineGap) / sy),
                Growth = growth,
                NewH = newH,
                Orig = orig,
                Set = set,
            });
        }

        if (targets.Count == 0) return;

        // Texts on the same row share one group (the tallest one decides how much room is added).
        targets.Sort((a, b) => a.RootY.CompareTo(b.RootY));
        var groups = new List<Group>();
        foreach (var t in targets)
        {
            var g = groups.Count > 0 ? groups[^1] : null;
            if (g != null && t.RootY < g.Bottom - 2f)
            {
                g.Pad = Math.Max(g.Pad, t.Pad);
                g.Growth = Math.Max(g.Growth, t.Growth);
                g.Bottom = Math.Max(g.Bottom, t.RootY + t.TextH);
                g.Members.Add(t.Ptr);
            }
            else
            {
                var ng = new Group { Top = t.RootY, Bottom = t.RootY + t.TextH, Pad = t.Pad, Growth = t.Growth };
                ng.Members.Add(t.Ptr);
                groups.Add(ng);
            }
        }

        // In fixed-frame windows each group only moves what is inside its own scrolling viewport,
        // so the window's frame and footer stay put.
        var fixedFrame = FixedFrame.Contains(state.Name);
        if (fixedFrame)
        {
            foreach (var g in groups)
                g.Container = g.Members.Count > 0 ? (nint)ClipAncestor((AtkResNode*)g.Members[0], root) : 0;
        }

        float Shift(AtkResNode* n, float rootY)
        {
            var total = 0f;
            foreach (var g in groups)
            {
                if (g.Container != 0 && !IsInside(n, (AtkResNode*)g.Container)) continue;
                if (rootY > g.Top + 0.5f) total += g.Extra;
                else if (rootY >= g.Top - 0.5f) total += g.Pad;
            }

            return total;
        }

        // Move every node by how much more room is above it than before, minus what its parent already moved.
        var rootYOfNode = new Dictionary<nint, float>();
        foreach (var e in entries) rootYOfNode[(nint)e.Node] = e.RootY;

        var shifts = new List<(Entry E, float Local)>();
        foreach (var e in entries)
        {
            // How far the parent already moved (a parent that is not in the list is measured directly).
            var parentShift = 0f;
            if (e.Parent != null && e.Parent != root)
            {
                if (rootYOfNode.TryGetValue((nint)e.Parent, out var pry)) parentShift = Shift(e.Parent, pry);
                else if (TryRootPosition(e.Parent, root, out _, out var py)) parentShift = Shift(e.Parent, py);
            }

            shifts.Add((e, Shift(e.Node, e.RootY) - parentShift));
        }

        foreach (var (e, local) in shifts)
        {
            if (Math.Abs(local) < 0.01f) continue;

            var y = e.Node->GetYFloat();
            e.Node->SetYFloat(y + local);
            state.MovedY[(nint)e.Node] = (e.Node->GetYFloat(), local);
        }

        foreach (var t in targets)
        {
            var node = (AtkResNode*)t.Ptr;
            var tn = (AtkTextNode*)t.Ptr;

            if (t.NewH != node->Height)
            {
                node->SetHeight(t.NewH);
                state.Grown[t.Ptr] = (t.NewH, t.NewH - t.BaseH);
            }

            if (t.Set != t.Orig) state.Spacing[t.Ptr] = (t.Orig, t.Set);

            node->IsDirty = true;
            node->DrawFlags |= 0x1;
            if (!linesOnly)
            {
                // Tooltip texts get the larger tooltip readings.
                state.Managed.Add(t.Ptr);
                managed.Add(t.Ptr);
            }
        }

        // The window and its background grow by everything that was added.
        var totalExtra = 0f;
        foreach (var g in groups) totalExtra += g.Extra;

        if (FixedFrame.Contains(state.Name))
        {
            // Fixed frame: grow the containers around each text up to (not including) the clipping
            // viewport, by the room added inside them.
            var grow = new Dictionary<nint, float>();
            foreach (var g in groups)
            {
                var seen = new HashSet<nint>();
                foreach (var member in g.Members)
                {
                    for (var p = ((AtkResNode*)member)->ParentNode; p != null && p != root; p = p->ParentNode)
                    {
                        if ((p->NodeFlags & NodeFlags.Clip) != 0) break;
                        if (!seen.Add((nint)p)) continue;
                        grow[(nint)p] = (grow.TryGetValue((nint)p, out var sum) ? sum : 0f) + g.Extra;
                    }
                }
            }

            foreach (var (ptr, extra) in grow)
                Grow(state, (AtkResNode*)ptr, extra);

            // The game works out how far a scrollbar can scroll once, from the content as it laid it
            // out. Lengthen each scrollbar by the room added inside the content it scrolls.
            foreach (var e in entries)
            {
                if ((int)e.Node->Type < 1000) continue;
                var component = ((AtkComponentNode*)e.Node)->Component;
                if (component == null || component->GetComponentType() != ComponentType.ScrollBar) continue;

                var sb = (AtkComponentScrollBar*)component;
                if (sb->ContentNode == null) continue;

                var added = 0f;
                foreach (var g in groups)
                {
                    foreach (var member in g.Members)
                    {
                        if (!IsInside((AtkResNode*)member, sb->ContentNode)) continue;
                        added += g.Extra;
                        break;
                    }
                }

                var add = (int)Math.Ceiling(added);
                if (add <= 0) continue;

                var origMax = sb->ScrollMaxPosition;
                var origOff = sb->ContentNodeOffScreenLength;
                sb->ScrollMaxPosition = origMax + add;
                sb->ContentNodeOffScreenLength = (short)Math.Clamp(origOff + add, short.MinValue, short.MaxValue);
                state.Scroll[(nint)sb] = (origMax, sb->ScrollMaxPosition, origOff, sb->ContentNodeOffScreenLength);
            }

            state.Active = true;
            LogBuild(state, targets, groups, totalExtra);
            return;
        }

        var rootNewH = (ushort)Math.Clamp(root->Height + totalExtra, 0f, ushort.MaxValue);
        state.Grown[(nint)root] = (rootNewH, rootNewH - (float)root->Height);
        root->SetHeight(rootNewH);

        foreach (var e in entries)
        {
            var node = e.Node;
            if (e.Parent != root || (int)node->Type < 1000) continue;
            if (Math.Abs(node->GetYFloat()) > 0.5f || node->Width != root->Width) continue;

            Grow(state, node, totalExtra);

            var component = ((AtkComponentNode*)node)->Component;
            if (component == null) continue;

            var inner = &component->UldManager;
            for (var j = 0; j < inner->NodeListCount; j++)
            {
                var child = inner->NodeList[j];
                if (child == null) continue;
                if (child->Type != NodeType.NineGrid && child->Type != NodeType.Collision) continue;
                if (child->Height < 40) continue;

                Grow(state, child, totalExtra);
            }
        }

        state.Active = true;

        LogBuild(state, targets, groups, totalExtra);
    }

    // The closest ancestor that clips its children (a scrolling viewport), or null.
    private static AtkResNode* ClipAncestor(AtkResNode* node, AtkResNode* root)
    {
        for (var p = node->ParentNode; p != null && p != root; p = p->ParentNode)
            if ((p->NodeFlags & NodeFlags.Clip) != 0) return p;
        return null;
    }

    private static bool IsInside(AtkResNode* node, AtkResNode* container)
    {
        for (var p = node; p != null; p = p->ParentNode)
            if (p == container) return true;
        return false;
    }

    private void LogBuild(State state, List<Target> targets, List<Group> groups, float totalExtra)
    {
        if (!config.LogMeasurements) return;

        Plugin.Log.Information("[Furigana] roomy {Name}: {T} texts, {G} rows, +{Extra}px", state.Name, targets.Count, groups.Count, totalExtra);
        foreach (var t in targets)
        {
            Plugin.Log.Information("[Furigana] roomy   id {Id} y {Y} spacing {O}->{S} pad {P} growth {Gr}",
                ((AtkResNode*)t.Ptr)->NodeId, t.RootY, t.Orig, t.Set, t.Pad, t.Growth);
        }
    }

    // Where the drawn text really is horizontally (the node is often wider than its text).
    private static (float Left, float Right) TextExtent(float x, float nodeWidth, float textWidth, byte alignmentFontType)
    {
        var a = alignmentFontType & 0x0F;
        var col = a < 9 ? a % 3 : 0; // 0 left, 1 centre, 2 right
        var w = Math.Min(Math.Max(textWidth, 1f), nodeWidth);
        return col switch
        {
            2 => (x + nodeWidth - w, x + nodeWidth),
            1 => (x + (nodeWidth - w) / 2f, x + (nodeWidth + w) / 2f),
            _ => (x, x + w),
        };
    }

    // How much to move a text down (or up, when negative) so the reading above it has exactly the room it needs.
    // The free space is measured from the closest content above, so the game's own empty space is used first
    // and removed when there is more than needed. Content that sits over the start of the text (an item icon
    // next to it) counts as well, so the reading never lands on top of it.
    private static float PadFor(List<(float Top, float Bottom, float Left, float Right)> content, float rootY, float ownH,
        (float Left, float Right) own, float needAbove)
    {
        var prevBottom = float.MinValue;
        foreach (var (top, bottom, left, right) in content)
        {
            if (Math.Abs(top - rootY) < 0.5f && Math.Abs(bottom - (rootY + ownH)) < 1.5f) continue; // the text itself

            if (bottom <= rootY + 1f)
            {
                if (bottom > prevBottom) prevBottom = bottom;
            }
            else if (top < rootY - 0.5f && right > own.Left && left < own.Right)
            {
                // Starts above the text and reaches into it, over the same columns.
                if (bottom > prevBottom) prevBottom = bottom;
            }
        }

        var free = prevBottom == float.MinValue ? needAbove : rootY - prevBottom;
        return (float)Math.Ceiling(Math.Max(-Math.Max(0f, free), needAbove - free));
    }

    // The game places the tooltip using its original height. After growing it, push it back up if its
    // bottom now runs past the bottom of the screen (pinned to the top if it is taller than the screen).
    // Only the root node moves: the window keeps the position the game gave it, so nothing is
    // remembered wrongly by the game or the HUD layout, and a smaller tooltip lands where it should.
    private static void KeepOnScreen(AtkUnitBase* addon, AtkResNode* root, State state)
    {
        // Lines-only windows (the quest tracker) stay where the HUD layout puts them.
        if (LinesOnly.Contains(state.Name)) return;

        var device = Device.Instance();
        if (device == null || device->Height == 0) return;

        var gameY = (float)addon->Y;
        var height = root->Height * root->ScaleY;
        var overflow = gameY + height - (float)device->Height;
        var desired = overflow > 0.5f ? Math.Max(0f, (float)Math.Floor(gameY - overflow)) : gameY;

        var current = root->GetYFloat();
        if (Math.Abs(current - desired) > 0.5f) root->SetYFloat(desired);

        state.Pushed = Math.Abs(desired - gameY) > 0.5f;
        state.AfterY = desired;
    }

    private static void Grow(State state, AtkResNode* node, float extra)
    {
        var newH = (ushort)Math.Clamp(node->Height + extra, 0f, ushort.MaxValue);
        state.Grown[(nint)node] = (newH, newH - (float)node->Height);
        node->SetHeight(newH);
    }
}
