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

    /// <summary>
    /// The screen rectangle of the outermost component (a node of type 1000 or above) the node sits in,
    /// below the window itself. Returns false when the node is not inside a component.
    /// </summary>
    public static bool TryGetOuterComponentRect(AtkResNode* node, out Vector2 min, out Vector2 max)
    {
        min = max = Vector2.Zero;
        AtkResNode* outer = null;

        for (var n = node->ParentNode; n != null; n = n->ParentNode)
        {
            if ((int)n->Type >= 1000) outer = n;
        }

        if (outer == null) return false;

        var scale = Scale(outer);
        min = new Vector2(outer->ScreenX, outer->ScreenY);
        max = min + new Vector2(outer->Width * scale.X, outer->Height * scale.Y);
        return max.X > min.X && max.Y > min.Y;
    }

    /// <summary>
    /// The screen rectangle of the nearest List or TreeList the node sits in. Some lists (the Mogmog
    /// guide book's) cut off their rows without a clip flag on any parent, so the list's own
    /// bounds are the only reliable edge.
    /// </summary>
    public static bool TryGetListRect(AtkResNode* node, out Vector2 min, out Vector2 max)
    {
        min = max = Vector2.Zero;

        for (var n = node->ParentNode; n != null; n = n->ParentNode)
        {
            if ((int)n->Type < 1000) continue;
            var component = ((AtkComponentNode*)n)->Component;
            if (component == null) continue;

            var kind = component->GetComponentType();
            if (kind != ComponentType.List && kind != ComponentType.TreeList) continue;

            var scale = Scale(n);
            min = new Vector2(n->ScreenX, n->ScreenY);
            max = min + new Vector2(n->Width * scale.X, n->Height * scale.Y);
            return max.X > min.X && max.Y > min.Y;
        }

        return false;
    }
}
