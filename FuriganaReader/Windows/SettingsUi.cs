using System;
using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace FuriganaReader.Windows;

/// <summary>Small helpers shared by the settings and debug windows.</summary>
internal static class SettingsUi
{
    /// <summary>
    /// A slider with a Reset button next to it that restores the default value.
    /// The configuration is saved when the user lets go of the slider or presses Reset.
    /// </summary>
    public static void Slider(
        Configuration config, string label, Func<float> get, Action<float> set,
        float min, float max, float defaultValue)
    {
        var value = get();
        if (ImGui.SliderFloat(label, ref value, min, max))
            set(value);

        if (ImGui.IsItemDeactivatedAfterEdit())
            config.Save();

        ImGui.SameLine();
        if (ImGui.SmallButton($"Reset##reset_{label}"))
        {
            set(defaultValue);
            config.Save();
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.BeginTooltip();
            ImGui.TextUnformatted($"Reset to default ({defaultValue.ToString("0.##", CultureInfo.InvariantCulture)})");
            ImGui.EndTooltip();
        }
    }

    // Colours of the game's highlighted labels: white text with a golden glow.
    private static readonly Vector4 GlowText = new(1f, 1f, 1f, 1f);
    private static readonly Vector4 GlowEdge = new(0.56f, 0.44f, 0.07f, 1f);

    /// <summary>
    /// A checkbox whose label is drawn like the game's highlighted labels (white with a golden glow)
    /// while it is on, and greyed out while it is off. Clicking the label toggles it too.
    /// </summary>
    public static bool GlowCheckbox(string label, ref bool value)
    {
        var changed = ImGui.Checkbox($"##glow_{label}", ref value);

        ImGui.SameLine();
        var pos = ImGui.GetCursorScreenPos();
        var size = ImGui.CalcTextSize(label);

        if (ImGui.InvisibleButton($"##glowlabel_{label}", new Vector2(size.X, Math.Max(size.Y, ImGui.GetFrameHeight()))))
        {
            value = !value;
            changed = true;
        }

        var drawList = ImGui.GetWindowDrawList();
        var textPos = new Vector2(pos.X, pos.Y + (ImGui.GetFrameHeight() - size.Y) / 2f);

        if (value)
        {
            var edge = ImGui.GetColorU32(GlowEdge);
            for (var dx = -1; dx <= 1; dx++)
            for (var dy = -1; dy <= 1; dy++)
                if (dx != 0 || dy != 0)
                    drawList.AddText(textPos + new Vector2(dx, dy), edge, label);

            drawList.AddText(textPos, ImGui.GetColorU32(GlowText), label);
        }
        else
        {
            drawList.AddText(textPos, ImGui.GetColorU32(ImGuiCol.TextDisabled), label);
        }

        return changed;
    }

    /// <summary>A section: its title, a separator, then its contents inside a bordered box that fits them.</summary>
    public static void Section(string title, Action content)
    {
        ImGui.TextUnformatted(title);
        ImGui.Separator();

        var style = ImGui.GetStyle();
        var pad = style.WindowPadding;
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;

        // The contents, indented by the window padding.
        ImGui.SetCursorScreenPos(start + pad);
        ImGui.BeginGroup();
        ImGui.PushID(title);
        content();
        ImGui.PopID();
        ImGui.EndGroup();

        // The box around them, as wide as the window and as tall as the contents.
        var bottom = ImGui.GetItemRectMax().Y + pad.Y;
        ImGui.GetWindowDrawList().AddRect(
            start, new Vector2(start.X + width, bottom),
            ImGui.GetColorU32(ImGuiCol.Border), style.ChildRounding);

        // Move below the box (the Dummy makes the window account for the space).
        ImGui.SetCursorScreenPos(new Vector2(start.X, bottom));
        ImGui.Dummy(new Vector2(width, style.ItemSpacing.Y));
    }
}
