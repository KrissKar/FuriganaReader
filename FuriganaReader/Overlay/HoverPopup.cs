using System;
using System.Numerics;
using System.Threading;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Interface.Utility;
using FuriganaReader.Core;

namespace FuriganaReader.Overlay;

/// <summary>
/// A text node the mouse is currently over: its window, text and its box on screen.
/// Scale is the node's real on-screen scale, WindowScale is the window's own scale (for debugging).
/// </summary>
public sealed record HoverHit(
    string Addon, string Text, Vector2 Pos, Vector2 Size, Vector2 Scale, float WindowScale);

/// <summary>
/// Shows a popup with furigana for the game text under the mouse.
/// TextCapture finds the text under the mouse (it already walks every open window) and calls
/// Submit. Draw runs once per frame in the ImGui pass and draws the popup.
/// All options come from the saved Configuration.
/// </summary>
public sealed class HoverPopup
{
    private readonly FuriganaService furigana;
    private readonly Configuration config;
    private HoverHit? pending;

    /// <summary>True when hover popups should be looked for this frame.</summary>
    public bool Active { get; private set; }

    public Vector2 MousePos { get; private set; }

    /// <summary>Raised every frame while the mouse is over a line of game text (game thread).</summary>
    public event Action<HoverHit>? Hovered;

    public HoverPopup(FuriganaService furigana, Configuration config)
    {
        this.furigana = furigana;
        this.config = config;
    }

    public void Submit(HoverHit hit) => Volatile.Write(ref pending, hit);

    private bool ModifierHeld() => config.HoverModifier switch
    {
        1 => Plugin.KeyState[VirtualKey.CONTROL],
        2 => Plugin.KeyState[VirtualKey.SHIFT],
        3 => Plugin.KeyState[VirtualKey.MENU],
        _ => true,
    };

    public void Draw()
    {
        var io = ImGui.GetIO();
        MousePos = io.MousePos;

        // Do nothing while the mouse is over one of our own windows or off the game window.
        // Hit testing and the debug list's hover pinning always run. Only the popup itself is optional.
        Active = !io.WantCaptureMouse && MousePos.X > -1000f;

        var hit = Interlocked.Exchange(ref pending, null);
        if (!Active || hit == null) return;

        // Lets the debug list highlight and pin this line.
        Hovered?.Invoke(hit);

        if (!config.HoverEnabled || !ModifierHeld()) return;

        var scale = ImGuiHelpers.GlobalScale;

        if (config.ShowHitBoxes)
        {
            // Debug aid: outline the text box we think the mouse is over, and show the scales
            // we measured. Change the HUD size in the game settings and the numbers should follow.
            var drawList = ImGui.GetForegroundDrawList();
            var color = ImGui.GetColorU32(new Vector4(1f, 0.8f, 0.2f, 1f));
            drawList.AddRect(hit.Pos, hit.Pos + hit.Size, color);

            var label = $"scale {hit.Scale.X:0.00} x {hit.Scale.Y:0.00}, window {hit.WindowScale:0.00}";
            drawList.AddText(hit.Pos + new Vector2(0f, hit.Size.Y + 2f), color, label);
        }

        var tokens = furigana.Analyze(hit.Text);
        if (tokens.Length == 0) return;

        var textSize = Math.Clamp(config.PopupTextSize, 0.6f, 3f);
        var rubySize = Math.Clamp(config.FuriganaSize, 0.3f, 0.8f);
        var wrapWidth = Math.Clamp(hit.Size.X * 1.3f * textSize / 1.2f, 320f * scale, 900f * scale);

        // Put the popup above the text, or below it if there is no room at the top.
        var viewport = ImGui.GetMainViewport().Size;
        var gap = 8f * scale;
        var x = Math.Clamp(hit.Pos.X, 0f, Math.Max(0f, viewport.X - wrapWidth - 24f * scale));

        if (hit.Pos.Y > 140f * scale)
            ImGui.SetNextWindowPos(new Vector2(x, hit.Pos.Y - gap), ImGuiCond.Always, new Vector2(0f, 1f));
        else
            ImGui.SetNextWindowPos(new Vector2(x, hit.Pos.Y + hit.Size.Y + gap), ImGuiCond.Always, Vector2.Zero);

        ImGui.BeginTooltip();
        RubyRenderer.Draw(tokens, wrapWidth, textSize, rubySize);
        ImGui.EndTooltip();
    }
}
