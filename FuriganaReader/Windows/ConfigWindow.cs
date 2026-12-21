using System;
using FuriganaReader.Core;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;

namespace FuriganaReader.Windows;

/// <summary>
/// Settings window in the shared look (<see cref="Theme"/>, gold for this plugin): a sidebar on
/// the left with the plugin's name and one entry per page (furigana, learning, readings
/// dictionary), the chosen page on the right. Fixed size. Every change is saved right away.
/// </summary>
public class ConfigWindow : Window, IDisposable
{
    private static readonly Vector2 WindowSize = new(620f, 470f);
    private static readonly string VersionText = "v" + Changelog.Display(Changelog.Current);
    private static readonly string[] Pages = ["Furigana", "Learn", "Dictionary"];
    private static readonly FontAwesomeIcon[] PageIcons = [FontAwesomeIcon.Language, FontAwesomeIcon.GraduationCap, FontAwesomeIcon.BookOpen];
    private static readonly string[] BoxStyles = ["Game banner", "Simple box"];
    private static readonly string[] ListStyles = ["Plugin window", "Game window"];

    private readonly Plugin plugin;
    private int page;
    private bool confirmingReset;

    public ConfigWindow(Plugin plugin)
        : base("Furigana Reader###FuriganaSettingsWindow")
    {
        Size = WindowSize;
        SizeCondition = ImGuiCond.Always;

        this.plugin = plugin;
    }

    public void Dispose() { }

    public override void PreDraw()
    {
        Flags = ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
        Theme.Push();
    }

    public override void PostDraw() => Theme.Pop();

    public override void Draw()
    {
        var config = plugin.Configuration;

        DrawSidebar(config);

        ImGui.SameLine(0f, 14f);
        ImGui.BeginChild("##page", Vector2.Zero, false);
        switch (page)
        {
            case 0: DrawFurigana(config); break;
            case 1: DrawLearn(config); break;
            case 2: DrawDictionary(); break;
        }
        ImGui.EndChild();
    }

    /// <summary>The plugin's name and version, the pages, and "Reset all settings" at the bottom.</summary>
    private void DrawSidebar(Configuration config)
    {
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Theme.CardBg);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(8f, 10f));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(4f, 4f));
        ImGui.BeginChild("##nav", new Vector2(170f, 0f), false, ImGuiWindowFlags.AlwaysUseWindowPadding);

        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 6f);
        using (Theme.TitleFont?.Push()) ImGui.TextUnformatted("Furigana Reader");
        // The version, a link to "What's new".
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 6f);
        var versionLink = VersionText + "  ·  What's new";
        var linkPos = ImGui.GetCursorScreenPos();
        if (ImGui.InvisibleButton("##whatsnew", ImGui.CalcTextSize(versionLink)))
            plugin.ShowChangelog();
        var linkHovered = ImGui.IsItemHovered();
        if (linkHovered) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        ImGui.GetWindowDrawList().AddText(linkPos, ImGui.GetColorU32(linkHovered ? Theme.AccentHover : Theme.TextDim), versionLink);
        ImGui.Dummy(new Vector2(0f, 8f));

        for (var i = 0; i < Pages.Length; i++)
        {
            if (Theme.NavItem("##nav" + i, PageIcons[i].ToIconString(), Pages[i], page == i))
                page = i;
        }

        // Reset, at the bottom of the sidebar.
        var bottom = ImGui.GetWindowHeight() - ImGui.GetStyle().WindowPadding.Y - ImGui.GetFrameHeight() - 6f;
        if (confirmingReset) bottom -= ImGui.GetTextLineHeightWithSpacing() + ImGui.GetFrameHeight();
        if (ImGui.GetCursorPosY() < bottom) ImGui.SetCursorPosY(bottom);
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 6f);
        if (!confirmingReset)
        {
            if (Theme.Button("Reset all settings"))
                confirmingReset = true;
        }
        else
        {
            ImGui.TextColored(new Vector4(1f, 0.8f, 0.4f, 1f), "Reset everything?");
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 6f);
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.TextDim);
            ImGui.TextWrapped("Your dictionary stays.");
            ImGui.PopStyleColor();
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 6f);
            if (Theme.AccentButton("Reset"))
            {
                config.ResetAll();
                confirmingReset = false;
            }
            ImGui.SameLine();
            if (Theme.Button("Cancel"))
                confirmingReset = false;
        }

        ImGui.EndChild();
        ImGui.PopStyleVar(2);
        ImGui.PopStyleColor();
    }

    private void DrawFurigana(Configuration config)
    {
        var changed = false;

        if (Theme.SectionTitle("Furigana", "Reset"))
            config.ResetInline();
        Theme.BeginCard();

        var enabled = config.InlineEnabled;
        if (Theme.CompactSwitchRow("Furigana", "Readings over the kanji in the game's text.", ref enabled))
        {
            config.InlineEnabled = enabled;
            changed = true;
        }

        ImGui.BeginDisabled(!config.InlineEnabled);
        Theme.ThinSeparator();
        var match = config.InlineMatchColors;
        if (Theme.CompactSwitchRow("Match text color", "Same colour and outline as the text.", ref match))
        {
            config.InlineMatchColors = match;
            changed = true;
        }

        Theme.ThinSeparator();
        var tooltips = config.FuriganaTooltips;
        if (Theme.CompactSwitchRow("Tooltips", "Room for furigana in action and item tooltips.", ref tooltips))
        {
            config.FuriganaTooltips = tooltips;
            changed = true;
        }

        Theme.ThinSeparator();
        var nameplates = config.NameplateFurigana;
        if (Theme.CompactSwitchRow("Nameplates", "Furigana on the names above characters.", ref nameplates))
        {
            config.NameplateFurigana = nameplates;
            changed = true;
        }

        Theme.ThinSeparator();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Text size");
        ImGui.SameLine(ImGui.GetCursorPosX() + 90f);
        var size = config.InlineMinSize;
        if (Theme.ValueSlider("##furiganasize", ref size, 6f, 24f, Configuration.Defaults.InlineMinSize, "%.1f", out var committed))
            config.InlineMinSize = size;
        if (committed) changed = true;
        ImGui.EndDisabled();

        Theme.EndCard();

        Theme.SectionTitle("Word meanings");
        Theme.BeginCard();
        var meanings = config.WordMeanings;
        if (Theme.CompactSwitchRow("Word meanings", "English meanings when you hover a word.", ref meanings))
        {
            config.WordMeanings = meanings;
            changed = true;
        }
        ImGui.BeginDisabled(!config.WordMeanings);
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Box style");
        ImGui.SameLine(ImGui.GetCursorPosX() + 90f);
        var boxStyle = config.MeaningBoxStyle;
        if (Theme.Segmented("##boxstyle", BoxStyles, ref boxStyle))
        {
            config.MeaningBoxStyle = boxStyle;
            changed = true;
        }
        ImGui.EndDisabled();
        Theme.EndCard();

        if (changed) config.Save();
    }

    private void DrawLearn(Configuration config)
    {
        Theme.SectionTitle("Learn");
        Theme.BeginCard();
        LearnRow("##kana", "Kana", "Hiragana and katakana charts. The place to start.", plugin.ToggleLearnUi);
        Theme.ThinSeparator();
        LearnRow("##words", "Vocabulary", "Japanese words by JLPT level, in kana first.", plugin.ToggleWordsUi);
        Theme.ThinSeparator();
        LearnRow("##particles", "Particles", "The small words that show each word's job.", plugin.ToggleParticlesUi);
        Theme.ThinSeparator();
        LearnRow("##radicals", "Radicals", "The parts kanji are drawn from, and what they mean.", plugin.ToggleRadicalsUi);
        Theme.EndCard();

        Theme.SectionTitle("Known kanji");
        Theme.BeginCard();
        LearnRow("##kanjilist", $"Kanji list  ·  {Plugin.Known.Count} learned",
            "Mark the kanji you know. Words made only of learned kanji lose their furigana.",
            plugin.ToggleKanjiListUi);

        Theme.ThinSeparator();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Open as");
        ImGui.SameLine(ImGui.GetCursorPosX() + 90f);
        var style = config.KanjiListStyle;
        if (Theme.Segmented("##kanjistyle", ListStyles, ref style))
        {
            config.KanjiListStyle = style;
            config.Save();
        }

        Theme.EndCard();
    }

    // A row of the Learn page: its name, centred on an "Open" button at the right edge (the same
    // width in every row, so they line up), and a description under both.
    private static void LearnRow(string id, string title, string description, Action open)
    {
        const float buttonWidth = 76f;
        var x = ImGui.GetCursorPosX();
        var y = ImGui.GetCursorPosY();
        var buttonHeight = ImGui.GetTextLineHeight() + 10f;

        ImGui.SetCursorPos(new Vector2(x + Theme.CardInnerWidth - buttonWidth, y));
        if (Theme.AccentButton("Open" + id, buttonWidth)) open();

        using (Theme.TitleFont?.Push())
        {
            ImGui.SetCursorPos(new Vector2(x, y + (buttonHeight - ImGui.GetTextLineHeight()) / 2f));
            ImGui.TextUnformatted(title);
        }

        ImGui.SetCursorPos(new Vector2(x, y + buttonHeight + 4f));
        ImGui.PushTextWrapPos(x + Theme.CardInnerWidth - buttonWidth - 16f);
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.TextDim);
        ImGui.TextWrapped(description);
        ImGui.PopStyleColor();
        ImGui.PopTextWrapPos();
    }

    private void DrawDictionary()
    {
        Theme.SectionTitle("Readings dictionary");
        Theme.BeginCard();

        var store = plugin.Furigana.Overrides;
        Theme.Label($"{store.ShippedCount} shipped, {store.UserCount} yours",
            "Add your own readings for words the dictionary gets wrong.");
        ImGui.Spacing();

        if (Theme.AccentButton("Edit my dictionary"))
            plugin.ToggleDictionaryUi();
        ImGui.SameLine();
        if (Theme.Button("View shipped dictionary"))
            plugin.ToggleShippedDictionaryUi();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("The words this plugin adds on top of the official dictionaries.");

        var problems = store.Problems;
        if (problems.Count > 0)
        {
            Theme.ThinSeparator();
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + Theme.CardInnerWidth);
            for (var i = 0; i < problems.Count && i < 5; i++)
                ImGui.TextColored(new Vector4(1f, 0.5f, 0.4f, 1f), problems[i]);
            if (problems.Count > 5)
                ImGui.TextDisabled($"...and {problems.Count - 5} more");
            ImGui.PopTextWrapPos();
        }

        Theme.EndCard();
    }
}
