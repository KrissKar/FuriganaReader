using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Windowing;
using FuriganaReader.Core;

namespace FuriganaReader.Windows;

/// <summary>
/// "What's new": a banner with the plugin's name and version, then what changed in each release
/// the player has not seen yet. Opens by itself once after an update; closing it marks the
/// running version as seen. Can be opened again from settings, then showing every release.
/// </summary>
public class ChangelogWindow : Window, IDisposable
{
    private static readonly Vector2 WindowSize = new(560f, 520f);
    private const float BannerHeight = 112f;

    private readonly Plugin plugin;
    private readonly IFontAtlas atlas;
    private readonly IFontHandle textFont;
    private readonly IFontHandle markFont;
    private ChangelogEntry[] entries = [];

    public ChangelogWindow(Plugin plugin)
        : base("What's new###FuriganaChangelog")
    {
        Size = WindowSize;
        SizeCondition = ImGuiCond.Always;
        this.plugin = plugin;

        // The notes can hold kana and words like gojūon, so they use Noto with those characters.
        var ranges = new List<ushort> { 0x20, 0x7E, 0xA0, 0x17F, 0x2010, 0x2027 };
        foreach (var ch in Changelog.Entries.SelectMany(e => e.Changes.Append(e.Title)).SelectMany(s => s).Where(c => c > 0x2FFF).Distinct())
        {
            ranges.Add(ch);
            ranges.Add(ch);
        }
        ranges.Add(0);

        atlas = Plugin.PluginInterface.UiBuilder.CreateFontAtlas(FontAtlasAutoRebuildMode.Async, true, "FuriganaChangelog");
        textFont = Noto(16f, ranges.ToArray());
        markFont = Noto(120f, ['新', '新', 0]);
    }

    public void Dispose() => atlas.Dispose();

    private IFontHandle Noto(float sizePx, ushort[] ranges) =>
        atlas.NewDelegateFontHandle(e =>
            e.OnPreBuild(tk => tk.AddDalamudAssetFont(
                DalamudAsset.NotoSansCjkMedium,
                new SafeFontConfig { SizePx = sizePx, GlyphRanges = ranges })));

    /// <summary>Opens with the releases newer than the last one seen (none: stays closed).</summary>
    public void OpenNew(Version? lastSeen)
    {
        // Players updating from before this window existed have seen nothing yet: show only the newest.
        entries = lastSeen == null
            ? Changelog.Since(null).Take(1).ToArray()
            : Changelog.Since(lastSeen).ToArray();
        IsOpen = entries.Length > 0;
    }

    /// <summary>Opens with every release.</summary>
    public void OpenAll()
    {
        entries = Changelog.Since(null).ToArray();
        IsOpen = true;
    }

    public override void OnClose()
    {
        plugin.Configuration.LastSeenChangelog = Changelog.Current.ToString();
        plugin.Configuration.Save();
    }

    public override void PreDraw()
    {
        Flags = ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoCollapse;
        Theme.Push();
    }

    public override void PostDraw() => Theme.Pop();

    public override void Draw()
    {
        DrawBanner();
        ImGui.Dummy(new Vector2(0f, 6f));

        var buttonHeight = ImGui.GetFrameHeight() + 10f;
        ImGui.BeginChild("##changes", new Vector2(0f, -buttonHeight - 8f), false);
        using (textFont.Available ? textFont.Push() : null)
        {
            for (var i = 0; i < entries.Length; i++)
            {
                if (i > 0) ImGui.Dummy(new Vector2(0f, 10f));
                DrawEntry(entries[i]);
            }
        }
        ImGui.EndChild();

        // "Got it", bottom right.
        const string label = "Got it";
        var width = ImGui.CalcTextSize(label).X + 24f;
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - width);
        if (Theme.AccentButton(label))
            IsOpen = false;
    }

    // A dark gold panel: the plugin's name, "What's new" and the version, with a faint 新 ("new") on the right.
    private void DrawBanner()
    {
        var draw = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        var size = new Vector2(ImGui.GetContentRegionAvail().X, BannerHeight);
        var end = pos + size;

        draw.AddRectFilled(pos, end, ImGui.GetColorU32(Theme.AccentDark), 10f);
        draw.PushClipRect(pos, end, true);
        draw.AddRectFilledMultiColor(pos + new Vector2(size.X * 0.45f, 0f), end,
            ImGui.GetColorU32(Vector4.Zero), ImGui.GetColorU32(new Vector4(0f, 0f, 0f, 0.35f)),
            ImGui.GetColorU32(new Vector4(0f, 0f, 0f, 0.35f)), ImGui.GetColorU32(Vector4.Zero));
        if (markFont.Available)
        {
            using (markFont.Push())
            {
                var markSize = ImGui.CalcTextSize("新");
                draw.AddText(new Vector2(end.X - markSize.X - 18f, pos.Y + (size.Y - markSize.Y) / 2f + 6f),
                    ImGui.GetColorU32(Theme.Accent with { W = 0.22f }), "新");
            }
        }
        draw.PopClipRect();
        draw.AddRect(pos, end, ImGui.GetColorU32(Theme.Accent with { W = 0.45f }), 10f, ImDrawFlags.None, 1f);

        // Name, title and version, left.
        var x = pos.X + 22f;
        var y = pos.Y + 20f;
        draw.AddText(new Vector2(x, y), ImGui.GetColorU32(Theme.Accent), "FURIGANA READER");
        y += ImGui.GetTextLineHeight() + 4f;
        using (Theme.HeaderFont?.Push())
        {
            draw.AddText(new Vector2(x, y), ImGui.GetColorU32(Theme.Text), "What's new");
            y += ImGui.GetTextLineHeight() + 6f;
        }

        var version = "v" + Changelog.Display(Changelog.Current);
        var versionSize = ImGui.CalcTextSize(version);
        var pillEnd = new Vector2(x + versionSize.X + 20f, y + versionSize.Y + 6f);
        draw.AddRectFilled(new Vector2(x, y), pillEnd, ImGui.GetColorU32(Theme.Accent), (pillEnd.Y - y) / 2f);
        draw.AddText(new Vector2(x + 10f, y + 3f), ImGui.GetColorU32(Theme.AccentText), version);

        ImGui.Dummy(size);
    }

    private static void DrawEntry(ChangelogEntry entry)
    {
        var draw = ImGui.GetWindowDrawList();
        ImGui.TextColored(Theme.Accent, "v" + Changelog.Display(entry.Version));
        ImGui.SameLine(0f, 10f);
        using (Theme.TitleFont?.Push()) ImGui.TextUnformatted(entry.Title);
        ImGui.Dummy(new Vector2(0f, 2f));

        var width = ImGui.GetContentRegionAvail().X;
        foreach (var change in entry.Changes)
        {
            var start = ImGui.GetCursorScreenPos();
            var line = ImGui.GetTextLineHeight();
            draw.AddCircleFilled(start + new Vector2(6f, line / 2f + 1f), 2.5f, ImGui.GetColorU32(Theme.Accent));
            ImGui.SetCursorScreenPos(start + new Vector2(18f, 0f));
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width - 24f);
            ImGui.TextWrapped(change);
            ImGui.PopTextWrapPos();
            ImGui.Dummy(new Vector2(0f, 2f));
        }
    }
}
