using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using FuriganaReader.Overlay;

namespace FuriganaReader.Windows;

/// <summary>
/// Debug Menu: dictionary status, tuning and debug options, and the list of captured lines.
/// Opened from the Debug Menu button in the settings window.
/// </summary>
public class DebugWindow : Window, IDisposable
{
    // A line counts as "being hovered" if the mouse was over it this recently.
    private const long HighlightMs = 300;

    private static readonly Vector4 Blue = new(0.6f, 0.8f, 1f, 1f);
    private static readonly Vector4 Yellow = new(1f, 0.85f, 0.3f, 1f);

    private readonly Plugin plugin;
    private string dumpName = "ActionDetail";

    public DebugWindow(Plugin plugin)
        : base("Debug Menu##FuriganaDebugMain")
    {
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(420, 300),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue)
        };

        this.plugin = plugin;
    }

    public void Dispose() { }

    private static void ModifierButton(Configuration config, string label, int value)
    {
        if (!ImGui.RadioButton(label, config.HoverModifier == value)) return;

        config.HoverModifier = value;
        config.Save();
    }

    public override void Draw()
    {
        var furigana = plugin.Furigana;
        var config = plugin.Configuration;
        var defaults = Configuration.Defaults;

        if (furigana.Error != null)
            ImGui.TextColored(new Vector4(1f, 0.4f, 0.4f, 1f), $"Dictionary error: {furigana.Error}");
        else if (furigana.Ready)
            ImGui.TextColored(new Vector4(0.5f, 1f, 0.5f, 1f), "Dictionary loaded");
        else
            ImGui.TextUnformatted("Loading dictionary...");

        ImGui.Spacing();

        SettingsUi.Section("Experimental", () =>
        {
            var roomy = config.FuriganaTooltips;
            if (ImGui.Checkbox("Furigana Tooltips (Experimental)", ref roomy))
            {
                config.FuriganaTooltips = roomy;
                config.Save();
            }

            var nameplates = config.NameplateFurigana;
            if (ImGui.Checkbox("Nameplate Furigana (Experimental)", ref nameplates))
            {
                config.NameplateFurigana = nameplates;
                config.Save();
            }

            SettingsUi.Slider(config, "Height offset",
                () => config.InlineVerticalOffset, v => config.InlineVerticalOffset = v,
                -0.4f, 0.4f, defaults.InlineVerticalOffset);
        });

        SettingsUi.Section("Furigana text popup", () =>
        {
            var hoverEnabled = config.HoverEnabled;
            if (ImGui.Checkbox("Show furigana popup when hovering text", ref hoverEnabled))
            {
                config.HoverEnabled = hoverEnabled;
                config.Save();
            }

            var showBoxes = config.ShowHitBoxes;
            if (ImGui.Checkbox("Outline text under the mouse (also shows scale values)", ref showBoxes))
            {
                config.ShowHitBoxes = showBoxes;
                config.Save();
            }

            ImGui.TextUnformatted("Only while holding:");
            ImGui.SameLine();
            ModifierButton(config, "Nothing", 0);
            ImGui.SameLine();
            ModifierButton(config, "Ctrl", 1);
            ImGui.SameLine();
            ModifierButton(config, "Shift", 2);
            ImGui.SameLine();
            ModifierButton(config, "Alt", 3);

            SettingsUi.Slider(config, "Popup text size",
                () => config.PopupTextSize, v => config.PopupTextSize = v,
                0.8f, 2.0f, defaults.PopupTextSize);

            SettingsUi.Slider(config, "Popup furigana size",
                () => config.FuriganaSize, v => config.FuriganaSize = v,
                0.35f, 0.8f, defaults.FuriganaSize);
        });

        SettingsUi.Section("Debug", () =>
        {
            // Frame cost of each part, averaged over the last second.
            var ms = FrameStats.Ms;
            var total = 0.0;
            foreach (var v in ms) total += v;
            ImGui.TextUnformatted($"Frame cost: {total:0.000} ms");
            ImGui.TextDisabled(
                $"tooltips {ms[0]:0.000}  overlay {ms[1]:0.000}  hover {ms[2]:0.000}  capture {ms[3]:0.000}  draw {ms[4]:0.000}");
            ImGui.TextDisabled($"text nodes {FrameStats.TextNodes:0}  readings {FrameStats.Readings:0} per frame");
            ImGui.Spacing();

            var showInlineBoxes = config.ShowInlineBoxes;
            if (ImGui.Checkbox("Show UI wireframe boxes", ref showInlineBoxes))
            {
                config.ShowInlineBoxes = showInlineBoxes;
                config.Save();
            }

            var logMeasure = config.LogMeasurements;
            if (ImGui.Checkbox("Log text measurements (see /xllog)", ref logMeasure))
            {
                config.LogMeasurements = logMeasure;
                config.Save();
            }

            if (config.LogMeasurements)
            {
                ImGui.SameLine();
                if (ImGui.SmallButton("Measure and log again"))
                    plugin.Overlay.ClearLayouts();
            }

            ImGui.Spacing();
            ImGui.TextUnformatted("Window inspector");
            ImGui.InputText("##dumpname", ref dumpName, 64);
            ImGui.SameLine();
            if (ImGui.Button("Dump next time it opens"))
                plugin.Overlay.RequestDump(dumpName);

            ImGui.TextDisabled("Then open that window in game (for tooltips, hover the item). Result is in /xllog.");

            ImGui.Spacing();
            if (ImGui.Button("Reset debug options"))
                config.ResetDebug();
        });

        // Capture list controls.
        var enabled = plugin.Capture.Enabled;
        if (ImGui.Checkbox("Capture text", ref enabled))
            plugin.Capture.Enabled = enabled;

        ImGui.SameLine();
        if (ImGui.Button("Clear"))
            plugin.Capture.Clear();

        ImGui.SameLine();
        if (ImGui.Button("Settings"))
            plugin.ToggleConfigUi();

        ImGui.TextDisabled("Hover text in the game to pin it to the top. Use Copy to paste it elsewhere.");

        ImGui.Separator();

        using var child = ImRaii.Child("FuriganaLines", Vector2.Zero, true);
        if (!child.Success) return;

        var lines = plugin.Capture.Lines;
        if (lines.Count == 0)
            ImGui.TextUnformatted("Nothing captured yet. Talk to an NPC, open the journal, or hover an item.");

        // Lines you have hovered come first (most recent on top), then everything else newest first.
        // Sorting by hover time means busy windows like the quest tracker cannot bury them.
        var ordered = lines
            .Select((line, index) => (Line: line, Index: index))
            .OrderByDescending(x => x.Line.LastHover)
            .ThenByDescending(x => x.Index)
            .ToList();

        var now = Environment.TickCount64;

        foreach (var (line, index) in ordered)
        {
            var hovered = line.LastHover != 0 && now - line.LastHover < HighlightMs;

            var startX = ImGui.GetCursorScreenPos().X;
            var width = ImGui.GetContentRegionAvail().X;

            ImGui.BeginGroup();

            ImGui.TextColored(Blue, line.Addon);

            ImGui.SameLine();
            if (ImGui.SmallButton($"Copy##copy{index}"))
                ImGui.SetClipboardText(line.Text);

            var tokens = line.Tokens;
            if (tokens != null && tokens.Length > 0)
            {
                ImGui.SameLine();
                if (ImGui.SmallButton($"Copy with readings##copyr{index}"))
                    ImGui.SetClipboardText(string.Concat(tokens.Select(t => t.Display)));
            }

            if (hovered)
            {
                ImGui.SameLine();
                ImGui.TextColored(Yellow, "hovering");
            }

            if (tokens == null)
            {
                ImGui.TextWrapped(line.Text + "  (analyzing...)");
            }
            else if (tokens.Length == 0)
            {
                ImGui.TextWrapped(line.Text + "  (no reading available)");
            }
            else
            {
                // Spaces between tokens so ImGui can wrap long Japanese lines.
                ImGui.TextWrapped(string.Join(" ", tokens.Select(t => t.Display)));
            }

            ImGui.EndGroup();

            if (hovered)
            {
                // Translucent highlight over the whole entry, so the text stays readable.
                var min = ImGui.GetItemRectMin();
                var max = ImGui.GetItemRectMax();
                var end = new Vector2(startX + width, max.Y);

                var drawList = ImGui.GetWindowDrawList();
                drawList.AddRectFilled(min, end, ImGui.GetColorU32(new Vector4(1f, 0.8f, 0.2f, 0.18f)));
                drawList.AddRect(min, end, ImGui.GetColorU32(new Vector4(1f, 0.8f, 0.2f, 0.9f)));
            }

            ImGui.Separator();
        }
    }
}
