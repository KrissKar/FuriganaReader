using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using FFXIVClientStructs.FFXIV.Component.GUI;
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using FuriganaReader.Core;

namespace FuriganaReader.Overlay;

public sealed class CapturedLine
{
    public string Addon { get; init; } = string.Empty;
    public string Text { get; init; } = string.Empty;

    /// <summary>Environment.TickCount64 of the last time the mouse was over this line. 0 = never.</summary>
    public long LastHover;

    // Filled in by a background task once the tokenizer has processed the line.
    public volatile Token[]? Tokens;
}

/// <summary>
/// Watches every open UI addon. It does three jobs:
/// 1. Keeps a list of recent lines that contain kanji (the debug list).
/// 2. Finds the text node under the mouse and hands it to the hover popup.
/// 3. Hands every drawn window to the inline furigana renderer.
/// </summary>
public sealed unsafe class TextCapture : IDisposable
{
    // HUD parts that update constantly and are not useful for reading practice.
    // An addon is skipped if its name starts with any of these.
    private static readonly string[] IgnoredPrefixes =
    {
        "_Action", "_Parameter", "_Status", "_Money", "_Exp", "_NaviMap", "_Gauge",
        "_Flytext", "ChatLog", "NamePlate", "_TargetInfo", "_FocusTargetInfo",
        "_PartyList", "_EnemyList", "_CastBar", "_LimitBreak",
    };

    // Ignored for the text list above, but these still get furigana over their text:
    // the player's cast bar, and the target and focus target bars (enemy names and their casts).
    private static readonly string[] OverlayOnlyPrefixes = { "_CastBar", "_TargetInfo", "_FocusTargetInfo" };

    // Dialogue boxes fill in their text after they open, so check them more often.
    private static readonly HashSet<string> FastAddons = new() { "Talk", "_BattleTalk" };

    // Scan timing. When a scan finds nothing new, the wait doubles up to the max.
    private const int FastBaseMs = 100;
    private const int FastMaxMs = 500;
    private const int NormalBaseMs = 400;
    private const int NormalMaxMs = 3000;

    private const int MaxLines = 200;

    private sealed class ScanState
    {
        public long LastScan;
        public int IntervalMs;
        public int Fingerprint;
    }

    private readonly FuriganaService furigana;
    private readonly HoverPopup hover;
    private readonly FuriganaOverlay overlay;
    private readonly List<CapturedLine> lines = new();
    private readonly Dictionary<string, CapturedLine> byKey = new();
    private readonly Dictionary<string, ScanState> states = new();

    public bool Enabled { get; set; } = true;

    // Only touched on the game's main thread (addon events and ImGui drawing).
    public IReadOnlyList<CapturedLine> Lines => lines;

    public TextCapture(FuriganaService furigana, HoverPopup hover, FuriganaOverlay overlay)
    {
        this.furigana = furigana;
        this.hover = hover;
        this.overlay = overlay;

        hover.Hovered += OnHovered;

        // No addon names given: these listen to every addon.
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostSetup, OnAddonEvent);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostRefresh, OnAddonEvent);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostDraw, OnAddonEvent);
    }

    public void Dispose()
    {
        hover.Hovered -= OnHovered;
        Plugin.AddonLifecycle.UnregisterListener(OnAddonEvent);
    }

    public void Clear()
    {
        lines.Clear();
        byKey.Clear();
        // Forget fingerprints so open windows get captured again right away.
        states.Clear();
    }

    // Called every frame while the mouse is over a line. Makes sure the line is in the list
    // and records when it was hovered, so the debug window can pin and highlight it.
    private void OnHovered(HoverHit hit)
    {
        try
        {
            var line = Add(hit.Addon, hit.Text, false);
            line.LastHover = Environment.TickCount64;
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "[Furigana] failed to record hovered text");
        }
    }

    private static bool IsIgnored(string name)
    {
        foreach (var prefix in IgnoredPrefixes)
            if (name.StartsWith(prefix, StringComparison.Ordinal))
                return true;
        return false;
    }

    private static bool IsOverlayOnly(string name)
    {
        foreach (var prefix in OverlayOnlyPrefixes)
            if (name.StartsWith(prefix, StringComparison.Ordinal))
                return true;
        return false;
    }

    private void OnAddonEvent(AddonEvent type, AddonArgs args)
    {
        try
        {
            var name = args.AddonName;
            var ignored = IsIgnored(name);
            if (ignored && !IsOverlayOnly(name)) return;

            var addon = (AtkUnitBase*)args.Addon.Address;
            if (addon == null) return;

            if (type == AddonEvent.PostDraw)
            {
                // Hover check runs every frame for every open window, but it only compares
                // numbers until the mouse is actually inside a text box, so it is cheap.
                if (hover.Active)
                {
                    var th = FrameStats.Start();
                    HitTest(name, addon->Scale, &addon->UldManager, hover.MousePos, 0);
                    FrameStats.Stop(FrameStats.Part.Hover, th);
                }

                // Furigana drawn over the text of this window.
                overlay.Collect(name, addon);
            }

            if (ignored || !Enabled) return;

            var fast = FastAddons.Contains(name);
            var baseMs = fast ? FastBaseMs : NormalBaseMs;
            var maxMs = fast ? FastMaxMs : NormalMaxMs;

            if (!states.TryGetValue(name, out var state))
            {
                state = new ScanState { IntervalMs = baseMs };
                states[name] = state;
            }

            // The game says this window has new data: go back to checking quickly,
            // and let the next draw do the actual scan.
            if (type == AddonEvent.PostRefresh)
            {
                state.IntervalMs = baseMs;
                return;
            }

            var now = Environment.TickCount64;
            if (type == AddonEvent.PostDraw && now - state.LastScan < state.IntervalMs) return;
            state.LastScan = now;

            var tc = FrameStats.Start();
            try
            {
                ScanWindow(name, addon, state, type, baseMs, maxMs);
            }
            finally
            {
                FrameStats.Stop(FrameStats.Part.Capture, tc);
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "[Furigana] failed to read addon text");
        }
    }

    private void ScanWindow(string name, AtkUnitBase* addon, ScanState state, AddonEvent type, int baseMs, int maxMs)
    {
        var found = new List<string>();
        CollectText(&addon->UldManager, found, 0);

        // Fingerprint of everything on screen in this window.
        var hash = new HashCode();
        foreach (var raw in found) hash.Add(raw);
        var fingerprint = hash.ToHashCode();

        if (type == AddonEvent.PostSetup || fingerprint != state.Fingerprint)
            state.IntervalMs = baseMs; // opened or changed: check quickly
        else
            state.IntervalMs = Math.Min(state.IntervalMs * 2, maxMs); // unchanged: slow down

        state.Fingerprint = fingerprint;

        // A window that just opened counts as a fresh sighting of its lines.
        var bump = type == AddonEvent.PostSetup;

        foreach (var raw in found)
        {
            var clean = TextUtil.Clean(raw);
            if (clean.Length == 0 || !TextUtil.HasKanji(clean)) continue;
            Add(name, clean, bump);
        }
    }

    private static void CollectText(AtkUldManager* manager, List<string> output, int depth)
    {
        for (var i = 0; i < manager->NodeListCount; i++)
        {
            var node = manager->NodeList[i];
            if (node == null) continue;
            if ((node->NodeFlags & NodeFlags.Visible) == 0) continue;

            if (node->Type == NodeType.Text)
            {
                var textNode = (AtkTextNode*)node;
                output.Add(textNode->NodeText.ToString());
            }
            else if ((int)node->Type >= 1000 && depth < 8)
            {
                // Component node: it has its own list of child nodes.
                var component = ((AtkComponentNode*)node)->Component;
                if (component != null)
                    CollectText(&component->UldManager, output, depth + 1);
            }
        }
    }

    // Looks for a visible text node whose screen box contains the mouse.
    // Windows are drawn back to front, so a later hit replaces an earlier one.
    private void HitTest(string addonName, float windowScale, AtkUldManager* manager, Vector2 mouse, int depth)
    {
        for (var i = 0; i < manager->NodeListCount; i++)
        {
            var node = manager->NodeList[i];
            if (node == null) continue;
            if ((node->NodeFlags & NodeFlags.Visible) == 0) continue;

            if (node->Type == NodeType.Text)
            {
                // Real on-screen size: the node's size times its own scale and every parent's.
                var scale = NodeGeometry.Scale(node);
                var x = node->ScreenX;
                var y = node->ScreenY;
                var w = node->Width * scale.X;
                var h = node->Height * scale.Y;

                if (mouse.X < x || mouse.X > x + w || mouse.Y < y || mouse.Y > y + h) continue;
                if (!NodeGeometry.IsEffectivelyVisible(node)) continue;

                var text = TextUtil.Clean(((AtkTextNode*)node)->NodeText.ToString());
                if (text.Length == 0 || !TextUtil.HasKanji(text)) continue;

                hover.Submit(new HoverHit(
                    addonName, text, new Vector2(x, y), new Vector2(w, h), scale, windowScale));
            }
            else if ((int)node->Type >= 1000 && depth < 8)
            {
                var component = ((AtkComponentNode*)node)->Component;
                if (component != null)
                    HitTest(addonName, windowScale, &component->UldManager, mouse, depth + 1);
            }
        }
    }

    // Adds a line to the list, or returns the existing one.
    private CapturedLine Add(string addon, string text, bool bump)
    {
        var key = addon + "\u0001" + text;

        if (byKey.TryGetValue(key, out var existing))
        {
            // Known line. Only move it to the top when its window just opened again.
            if (bump && lines[^1] != existing)
            {
                lines.Remove(existing);
                lines.Add(existing);
            }

            return existing;
        }

        var line = new CapturedLine { Addon = addon, Text = text };
        lines.Add(line);
        byKey[key] = line;

        if (lines.Count > MaxLines)
        {
            // Drop the oldest line, but keep lines the user has hovered if possible.
            var index = lines.FindIndex(l => l.LastHover == 0);
            if (index < 0) index = 0;

            var oldest = lines[index];
            lines.RemoveAt(index);
            byKey.Remove(oldest.Addon + "\u0001" + oldest.Text);
        }

        // Tokenize off the game thread so the game never stutters.
        _ = Task.Run(async () =>
        {
            try
            {
                await furigana.LoadTask.ConfigureAwait(false);
                line.Tokens = furigana.Analyze(text);
            }
            catch (Exception ex)
            {
                Plugin.Log.Error(ex, "[Furigana] analysis failed");
            }
        });

        return line;
    }
}
