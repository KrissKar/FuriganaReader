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
