using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace FuriganaReader.Windows;

/// <summary>Settings window. Every change is saved right away.</summary>
public class ConfigWindow : Window, IDisposable
{
    // Game icon shown in front of the "Match text color" label. Paste the character between the quotes.
    private const string MatchColorIcon = " ";

    private readonly Plugin plugin;
    private bool confirmingReset;

    public ConfigWindow(Plugin plugin)
        : base("Furigana Settings###FuriganaSettingsWindow")
    {
        Size = new Vector2(480, 520);
        SizeCondition = ImGuiCond.FirstUseEver;

        this.plugin = plugin;
    }

    public void Dispose() { }

    public override void Draw()
    {
        var config = plugin.Configuration;
        var defaults = Configuration.Defaults;

        // Furigana over the game's text.
        ImGui.TextUnformatted("Main settings");
        ImGui.SameLine();
        if (ImGui.SmallButton("Reset section##inline"))
            config.ResetInline();

        // Debug Menu button on the right of the same row.
        var debugWidth = ImGui.CalcTextSize("Debug Menu").X + ImGui.GetStyle().FramePadding.X * 2f;
        ImGui.SameLine(ImGui.GetWindowContentRegionMax().X - debugWidth);
        if (ImGui.SmallButton("Debug Menu"))
            plugin.ToggleDebugUi();

        ImGui.Separator();

        var inlineEnabled = config.InlineEnabled;
        if (ImGui.Checkbox("Enable Furigana", ref inlineEnabled))
        {
            config.InlineEnabled = inlineEnabled;
            config.Save();
        }

        var matchColors = config.InlineMatchColors;
        if (SettingsUi.GlowCheckbox(MatchColorIcon + "Match text color", ref matchColors))
        {
            config.InlineMatchColors = matchColors;
            config.Save();
        }

        var tooltips = config.FuriganaTooltips;
        if (ImGui.Checkbox("Furigana Tooltips", ref tooltips))
        {
            config.FuriganaTooltips = tooltips;
            config.Save();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Adds line spacing to action and item tooltips so the furigana fits.");

        var nameplates = config.NameplateFurigana;
        if (ImGui.Checkbox("Nameplate Furigana", ref nameplates))
        {
            config.NameplateFurigana = nameplates;
            config.Save();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Shows furigana on the names above characters.");

        var meanings = config.WordMeanings;
        if (ImGui.Checkbox("Word meanings on hover", ref meanings))
        {
            config.WordMeanings = meanings;
            config.Save();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Shows the English meanings of a word while the mouse is over it.");

        // Look of the meaning box, only while meanings are on.
        using (Dalamud.Interface.Utility.Raii.ImRaii.Disabled(!config.WordMeanings))
        {
            ImGui.Indent();
            ImGui.TextUnformatted("Box style:");
            ImGui.SameLine();
            if (ImGui.RadioButton("Game banner", config.MeaningBoxStyle == 0))
            {
                config.MeaningBoxStyle = 0;
                config.Save();
            }

            ImGui.SameLine();
            if (ImGui.RadioButton("Simple box", config.MeaningBoxStyle == 1))
            {
                config.MeaningBoxStyle = 1;
                config.Save();
            }

            ImGui.Unindent();
        }

        SettingsUi.Slider(config, "Furigana text size",
            () => config.InlineMinSize, v => config.InlineMinSize = v,
            6f, 24f, defaults.InlineMinSize);

        // Kanji the user already knows.
        ImGui.Spacing();
        ImGui.TextUnformatted("Known kanji");
        ImGui.Separator();

        ImGui.TextWrapped("Mark the kanji you know. Words made only of learned kanji lose their furigana.");
        ImGui.TextUnformatted($"Learned: {Plugin.Known.Count} kanji");

        if (ImGui.Button("Open kanji list"))
            plugin.ToggleKanjiListUi();

        ImGui.SameLine();
        ImGui.TextUnformatted("Style:");
        var style = config.KanjiListStyle;
        ImGui.SameLine();
        if (ImGui.RadioButton("Plugin window##kanjistyle", style == 0)) style = 0;
        ImGui.SameLine();
        if (ImGui.RadioButton("Game window##kanjistyle", style == 1)) style = 1;
        if (style != config.KanjiListStyle)
        {
            config.KanjiListStyle = style;
            config.Save();
        }

        // Reading overrides.
        ImGui.Spacing();
        ImGui.TextUnformatted("Readings dictionary");
        ImGui.Separator();

        ImGui.TextWrapped("Add your own readings for words the dictionary gets wrong.");

        var store = plugin.Furigana.Overrides;
        ImGui.TextUnformatted($"Loaded: {store.ShippedCount} shipped, {store.UserCount} yours");

        if (ImGui.Button("View shipped dictionary"))
            plugin.ToggleShippedDictionaryUi();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("The words this plugin adds on top of the official dictionaries");

        ImGui.SameLine();
        if (ImGui.Button("Edit my dictionary"))
            plugin.ToggleDictionaryUi();

        var problems = store.Problems;
        for (var i = 0; i < problems.Count && i < 5; i++)
            ImGui.TextColored(new Vector4(1f, 0.5f, 0.4f, 1f), problems[i]);

        if (problems.Count > 5)
            ImGui.TextUnformatted($"...and {problems.Count - 5} more");

        // Reset everything.
        ImGui.Spacing();
        ImGui.Separator();

        if (!confirmingReset)
        {
            if (ImGui.Button("Reset all settings"))
                confirmingReset = true;
        }
        else
        {
            ImGui.TextColored(new Vector4(1f, 0.8f, 0.4f, 1f), "Reset everything? Your dictionary entries stay.");
            ImGui.SameLine();
            if (ImGui.Button("Yes, reset"))
            {
                config.ResetAll();
                confirmingReset = false;
            }

            ImGui.SameLine();
            if (ImGui.Button("Cancel"))
                confirmingReset = false;
        }
    }

}
