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

/// <summary>Painting the collected readings with ImGui: spreading, clipping and hiding covered ones.</summary>
public sealed unsafe partial class FuriganaOverlay
{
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
}
