using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using FuriganaReader.Core;

namespace FuriganaReader.Windows;

/// <summary>
/// A read-only list of the entries shipped with the plugin (Overrides.default.txt), so users can
/// tell which readings and meanings come from this plugin rather than from the official
/// dictionaries (MeCab / IPADIC and JMdict).
/// </summary>
public class ShippedDictionaryWindow : Window
{
    private static readonly Vector4 Gray = new(0.65f, 0.65f, 0.65f, 1f);

    private readonly Plugin plugin;
    private string filter = string.Empty;

    public ShippedDictionaryWindow(Plugin plugin)
        : base("Shipped Dictionary###FuriganaShippedDictionaryWindow")
    {
        Size = new Vector2(640, 480);
        SizeCondition = ImGuiCond.FirstUseEver;

        this.plugin = plugin;
    }

    public override void PreDraw() => Theme.Push();

    public override void PostDraw() => Theme.Pop();

    public override void Draw()
    {
        var entries = plugin.Furigana.Overrides.ShippedEntries;

        ImGui.TextWrapped(
            "These words are added by Furigana Reader on top of the official dictionaries, mostly " +
            "FFXIV names and terms they read wrongly or do not know. They cannot be edited here; " +
            "an entry in My Dictionary with the same text takes priority.");
        ImGui.Spacing();

        ImGui.SetNextItemWidth(260f * Scale());
        ImGui.InputTextWithHint("##shippedfilter", "Search word, reading or meaning", ref filter, 100);
        ImGui.SameLine();
        ImGui.TextColored(Gray, $"{entries.Count} entries");

        var shown = string.IsNullOrWhiteSpace(filter)
            ? entries
            : entries.Where(e => Matches(e, filter.Trim())).ToList();

        const ImGuiTableFlags flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV |
                                      ImGuiTableFlags.BordersOuter | ImGuiTableFlags.ScrollY |
                                      ImGuiTableFlags.Resizable;

        using var table = ImRaii.Table("ShippedEntries", 3, flags, Vector2.Zero);
        if (!table.Success) return;

        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Word", ImGuiTableColumnFlags.WidthFixed, 140f * Scale());
        ImGui.TableSetupColumn("Reading", ImGuiTableColumnFlags.WidthFixed, 160f * Scale());
        ImGui.TableSetupColumn("Meaning", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableHeadersRow();

        if (shown.Count == 0)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextColored(Gray, entries.Count == 0 ? "No shipped entries loaded." : "No matches.");
            return;
        }

        foreach (var entry in shown)
        {
            ImGui.TableNextRow();

            ImGui.TableNextColumn();
            ImGui.TextUnformatted(entry.Match);

            ImGui.TableNextColumn();
            var reading = Reading(entry);
            if (reading.Length > 0) ImGui.TextUnformatted(reading);
            else ImGui.TextColored(Gray, "(dictionary)");

            ImGui.TableNextColumn();
            if (!string.IsNullOrEmpty(entry.Meaning)) ImGui.TextWrapped(entry.Meaning);
            else ImGui.TextColored(Gray, "(dictionary)");
        }
    }

    // The whole word in kana, e.g. 飛空艇 -> ひくうてい. Empty when the entry only adds a meaning.
    private static string Reading(UserEntryInfo entry) =>
        entry.Parts.Any(p => p.Reading != null)
            ? string.Concat(entry.Parts.Select(p => p.Reading ?? p.Text))
            : string.Empty;

    private static bool Matches(UserEntryInfo entry, string text) =>
        entry.Match.Contains(text, StringComparison.OrdinalIgnoreCase) ||
        Reading(entry).Contains(text, StringComparison.OrdinalIgnoreCase) ||
        (entry.Meaning?.Contains(text, StringComparison.OrdinalIgnoreCase) ?? false);

    private static float Scale() => ImGuiHelpers.GlobalScale;
}
