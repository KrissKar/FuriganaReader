using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using FuriganaReader.Core;

namespace FuriganaReader.Windows;

/// <summary>
/// The user's own reading corrections. Type a word, type a reading for each run of kanji,
/// optionally a meaning, press + to add it. Entries are listed below and can be removed while
/// holding Ctrl.
/// </summary>
public class DictionaryWindow : Window, IDisposable
{
    private sealed class Segment
    {
        public string Text = string.Empty;
        public bool IsKanji;
        public string Reading = string.Empty;
    }

    private static readonly Vector4 Gray = new(0.65f, 0.65f, 0.65f, 1f);
    private static readonly Vector4 Red = new(1f, 0.45f, 0.4f, 1f);
    private static readonly Vector4 Green = new(0.5f, 1f, 0.5f, 1f);

    private readonly Plugin plugin;
    private readonly List<Segment> segments = new();

    // Readings typed for a kanji run, kept so editing the word does not wipe them.
    private readonly Dictionary<string, string> remembered = new();

    private string wordText = string.Empty;
    private string meaningText = string.Empty;
    private string builtFor = string.Empty;
    private string statusText = string.Empty;
    private bool statusIsError;

    public DictionaryWindow(Plugin plugin)
        : base("My Dictionary###FuriganaDictionaryWindow")
    {
        Size = new Vector2(760, 520);
        SizeCondition = ImGuiCond.FirstUseEver;

        this.plugin = plugin;
    }

    public void Dispose() { }

    public override void PreDraw() => Theme.Push();

    public override void PostDraw() => Theme.Pop();

    public override void Draw()
    {
        var store = plugin.Furigana.Overrides;
        var scale = ImGuiHelpers.GlobalScale;

        DrawEntryRow(store, scale);

        ImGui.Separator();

        DrawEntryList(store, scale);
    }

    // The top part: word box, one reading box per run of kanji, and the add button.
    // Every box is a group of a title line and an input box, and every group in a row starts at the
    // same height, so the titles and the boxes line up.
    private void DrawEntryRow(UserDictionary store, float scale)
    {
        var lineHeight = ImGui.GetTextLineHeight();
        var spacing = 8f * scale;
        var rightEdge = ImGui.GetWindowPos().X + ImGui.GetWindowWidth() - 24f * scale;

        // A reading box is wide enough for six hiragana.
        var readingWidth = ImGui.CalcTextSize("ああああああ").X + ImGui.GetStyle().FramePadding.X * 2f;

        ImGui.TextUnformatted("Enter a sentence or kanji you want to add.");
        ImGui.Spacing();

        var rowTop = ImGui.GetCursorScreenPos().Y;

        // Word box.
        ImGui.BeginGroup();
        ImGui.TextUnformatted("New entry:");
        ImGui.SetNextItemWidth(300f * scale);
        ImGui.InputText("##newentry", ref wordText, 200);
        ImGui.EndGroup();

        if (wordText != builtFor) Rebuild();

        // Kanji runs get a reading box with the kanji as its title. Everything else is shown as is.
        for (var i = 0; i < segments.Count; i++)
        {
            var segment = segments[i];
            var width = segment.IsKanji
                ? Math.Max(readingWidth, ImGui.CalcTextSize(segment.Text).X)
                : ImGui.CalcTextSize(segment.Text).X;

            rowTop = PlaceNext(width, rightEdge, spacing, rowTop);

            ImGui.BeginGroup();
            if (segment.IsKanji)
            {
                var titleWidth = ImGui.CalcTextSize(segment.Text).X;
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0f, (width - titleWidth) / 2f));
                ImGui.TextUnformatted(segment.Text);

                var reading = segment.Reading;
                ImGui.SetNextItemWidth(width);
                ImGui.InputText($"##reading{i}", ref reading, 64);
                segment.Reading = reading;
            }
            else
            {
                // An empty title line, then the text centred on the input boxes.
                ImGui.Dummy(new Vector2(1f, lineHeight));
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted(segment.Text);
            }

            ImGui.EndGroup();
        }

        // Add button, the same height as the input boxes.
        var canAdd = Validate(out var hint, out var hintIsError);
        var buttonSize = new Vector2(ImGui.GetFrameHeight() * 1.6f, ImGui.GetFrameHeight());

        rowTop = PlaceNext(buttonSize.X, rightEdge, spacing, rowTop);
        ImGui.BeginGroup();
        ImGui.Dummy(new Vector2(1f, lineHeight));
        using (ImRaii.Disabled(!canAdd))
        {
            if (IconButton(FontAwesomeIcon.Plus, "addentry", buttonSize))
                TryAdd(store);
        }

        ImGui.EndGroup();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Add this entry");

        // Optional meaning, shown when the word is hovered in the game.
        ImGui.Spacing();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Meaning (optional):");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(Math.Max(200f * scale, ImGui.GetContentRegionAvail().X - 8f * scale));
        ImGui.InputTextWithHint("##meaning", "e.g. replica; clone   (separate several meanings with |)", ref meaningText, 300);

        // Hint or result message.
        if (statusText.Length > 0)
            ImGui.TextColored(statusIsError ? Red : Green, statusText);
        else if (hint.Length > 0)
            ImGui.TextColored(hintIsError ? Red : Gray, hint);
        else
            ImGui.TextColored(Gray, "Type a reading under the kanji, a meaning, or both.");
    }

    // A button showing an icon from the icon font.
    private static bool IconButton(FontAwesomeIcon icon, string id, Vector2 size)
    {
        using (ImRaii.PushFont(UiBuilder.IconFont))
            return ImGui.Button($"{icon.ToIconString()}##{id}", size);
    }

    // The bottom part: the user's entries, newest first.
    private void DrawEntryList(UserDictionary store, float scale)
    {
        ImGui.TextUnformatted("My Entries");
        ImGui.SameLine();
        ImGui.TextColored(Gray, "(hold Ctrl to enable the remove buttons)");

        var ctrlHeld = ImGui.GetIO().KeyCtrl || Plugin.KeyState[VirtualKey.CONTROL];
        var entries = store.UserEntries;

        using var child = ImRaii.Child("EntryList", Vector2.Zero, true);
        if (!child.Success) return;

        if (entries.Count == 0)
        {
            ImGui.TextColored(Gray, "No entries yet.");
            return;
        }

        UserEntryInfo? toRemove = null;
        var buttonSize = new Vector2(ImGui.GetFrameHeight() * 1.6f, ImGui.GetFrameHeight());

        for (var i = entries.Count - 1; i >= 0; i--)
        {
            var entry = entries[i];

            var startX = ImGui.GetCursorPosX();
            var available = ImGui.GetContentRegionAvail().X;

            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(entry.Display);

            // Remove button on the right, only usable while Ctrl is held.
            ImGui.SameLine();
            ImGui.SetCursorPosX(startX + available - buttonSize.X - 16f * scale);
            using (ImRaii.Disabled(!ctrlHeld))
            {
                if (IconButton(FontAwesomeIcon.TrashAlt, $"remove{i}", buttonSize))
                    toRemove = entry;
            }

            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip(ctrlHeld ? "Remove this entry" : "Hold Ctrl to remove");

            ImGui.Separator();
        }

        if (toRemove != null)
        {
            if (store.RemoveUserEntry(toRemove))
            {
                statusText = string.Empty;
            }
            else
            {
                statusText = "Could not update your dictionary file.";
                statusIsError = true;
            }
        }
    }

    // Puts the next group beside the last one at the top of the row, or starts a new row if it does not fit.
    // Returns the top of the row the group is placed in.
    private static float PlaceNext(float width, float rightEdge, float spacing, float rowTop)
    {
        // The cursor is placed directly instead of with SameLine: SameLine also carries over the text
        // offset of the previous input box, which pushed the next title and box a few pixels down.
        var lastRight = ImGui.GetItemRectMax().X;
        if (lastRight + spacing + width <= rightEdge)
        {
            ImGui.SetCursorScreenPos(new Vector2(lastRight + spacing, rowTop));
            return rowTop;
        }

        return ImGui.GetCursorScreenPos().Y;
    }

    // Splits the typed word into runs of kanji and runs of everything else.
    private void Rebuild()
    {
        foreach (var segment in segments)
        {
            if (segment.IsKanji && segment.Reading.Length > 0)
                remembered[segment.Text] = segment.Reading;
        }

        segments.Clear();

        var word = wordText.Trim();
        var start = 0;
        while (start < word.Length)
        {
            var kanji = TextUtil.IsKanji(word[start]);
            var end = start;
            while (end < word.Length && TextUtil.IsKanji(word[end]) == kanji) end++;

            var text = word[start..end];
            var reading = string.Empty;
            if (kanji) remembered.TryGetValue(text, out reading);

            segments.Add(new Segment { Text = text, IsKanji = kanji, Reading = reading ?? string.Empty });
            start = end;
        }

        builtFor = wordText;
        statusText = string.Empty;
    }

    // True when the entry can be added. Also gives a short hint about what is missing.
    private bool Validate(out string hint, out bool isError)
    {
        hint = string.Empty;
        isError = false;

        var word = wordText.Trim();
        if (word.Length == 0) return false;

        if (word.Contains('[') || word.Contains(']') || word.Contains('='))
        {
            hint = "The text cannot contain [, ] or =.";
            isError = true;
            return false;
        }

        if (meaningText.Contains('[') || meaningText.Contains(']') || meaningText.Contains('='))
        {
            hint = "The meaning cannot contain [, ] or =.";
            isError = true;
            return false;
        }

        var kanjiSegments = segments.Where(s => s.IsKanji).ToList();
        if (kanjiSegments.Count == 0)
        {
            hint = "No kanji found in this text.";
            return false;
        }

        // Readings are optional when a meaning is given: then the word keeps its normal reading.
        var filled = kanjiSegments.Count(k => k.Reading.Trim().Length > 0);
        var hasMeaning = meaningText.Trim().Length > 0;
        if (filled == 0)
        {
            if (hasMeaning) return true;
            hint = "Type a reading under the kanji, a meaning, or both.";
            return false;
        }

        foreach (var segment in kanjiSegments)
        {
            var reading = segment.Reading.Trim();
            if (reading.Length == 0)
            {
                hint = "Fill every reading box, or leave them all empty to add only a meaning.";
                return false;
            }

            if (!reading.All(TextUtil.IsKana))
            {
                hint = "Readings can only use hiragana or katakana.";
                isError = true;
                return false;
            }
        }

        return true;
    }

    private void TryAdd(UserDictionary store)
    {
        // Build the file line, e.g. 狼[おおかみ]の首輪[くびわ].
        // With a meaning: 複製体[ふくせいたい] = replica; clone
        // Without readings (only a meaning) the word is written as it is.
        var withReadings = segments.Any(s => s.IsKanji && s.Reading.Trim().Length > 0);
        var line = string.Concat(segments.Select(s =>
            s.IsKanji && withReadings ? $"{s.Text}[{s.Reading.Trim()}]" : s.Text));
        var meaning = meaningText.Trim();
        if (meaning.Length > 0) line += " = " + meaning;
        var word = wordText.Trim();

        if (store.AddUserEntry(line, out var error))
        {
            statusText = $"Added {word}";
            statusIsError = false;

            wordText = string.Empty;
            meaningText = string.Empty;
            builtFor = string.Empty;
            segments.Clear();
            remembered.Clear();
        }
        else
        {
            statusText = error;
            statusIsError = true;
        }
    }
}
