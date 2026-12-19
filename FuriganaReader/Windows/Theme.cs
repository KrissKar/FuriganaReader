using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;

namespace FuriganaReader.Windows;

/// <summary>
/// The plugin's look (shared with FineMotion, in gold instead of blue): a dark window, rounded cards, toggle switches and
/// a line of description under each setting. Pushed around our own windows only (Push in PreDraw,
/// Pop in PostDraw), so other plugins keep theirs.
/// </summary>
public static class Theme
{
    // The palette. Change these to restyle everything.
    // The accent, gold for Furigana Reader (FineMotion uses samurai blue). AccentText: text drawn on the accent.
    public static readonly Vector4 Accent = Rgb(0xD4, 0xA5, 0x2C);
    public static readonly Vector4 AccentHover = Rgb(0xE6, 0xBC, 0x4A);
    public static readonly Vector4 AccentDark = Rgb(0x4F, 0x3D, 0x12);
    public static readonly Vector4 AccentText = Rgb(0x1A, 0x15, 0x08);
    public static readonly Vector4 WindowBg = Rgb(0x13, 0x15, 0x1A);
    public static readonly Vector4 CardBg = Rgb(0x1C, 0x1F, 0x26);
    public static readonly Vector4 CardBorder = Rgb(0x2A, 0x2E, 0x38);
    public static readonly Vector4 Frame = Rgb(0x26, 0x2A, 0x33);
    public static readonly Vector4 FrameHover = Rgb(0x30, 0x35, 0x40);
    public static readonly Vector4 Text = Rgb(0xE8, 0xEA, 0xEF);
    public static readonly Vector4 TextDim = Rgb(0x8C, 0x93, 0xA1);
    public static readonly Vector4 SwitchOff = Rgb(0x3A, 0x3F, 0x4B);

    private static readonly (ImGuiCol Col, Vector4 Value)[] Colors =
    [
        (ImGuiCol.WindowBg, WindowBg),
        (ImGuiCol.TitleBg, WindowBg),
        (ImGuiCol.TitleBgActive, AccentDark),
        (ImGuiCol.TitleBgCollapsed, WindowBg),
        (ImGuiCol.Text, Text),
        (ImGuiCol.TextDisabled, TextDim),
        (ImGuiCol.FrameBg, Frame),
        (ImGuiCol.FrameBgHovered, FrameHover),
        (ImGuiCol.FrameBgActive, FrameHover),
        (ImGuiCol.CheckMark, Accent),
        (ImGuiCol.SliderGrab, Accent),
        (ImGuiCol.SliderGrabActive, AccentHover),
        (ImGuiCol.Button, Frame),
        (ImGuiCol.ButtonHovered, AccentDark),
        (ImGuiCol.ButtonActive, Accent),
        (ImGuiCol.Header, AccentDark),
        (ImGuiCol.HeaderHovered, Accent with { W = 0.6f }),
        (ImGuiCol.HeaderActive, Accent),
        (ImGuiCol.Separator, CardBorder),
        (ImGuiCol.Border, CardBorder),
        (ImGuiCol.ScrollbarGrab, Frame),
        (ImGuiCol.ScrollbarGrabHovered, FrameHover),
    ];

    private static readonly (ImGuiStyleVar Var, float Value)[] Floats =
    [
        (ImGuiStyleVar.WindowRounding, 10f),
        (ImGuiStyleVar.ChildRounding, 8f),
        (ImGuiStyleVar.FrameRounding, 6f),
        (ImGuiStyleVar.GrabRounding, 6f),
        (ImGuiStyleVar.PopupRounding, 6f),
        (ImGuiStyleVar.ScrollbarRounding, 6f),
        (ImGuiStyleVar.WindowBorderSize, 0f),
    ];

    /// <summary>The header's large font and the setting titles' slightly larger one (real sizes, not scaled, so they stay sharp).</summary>
    public static IFontHandle? HeaderFont { get; private set; }
    public static IFontHandle? TitleFont { get; private set; }
    public static IFontHandle? IconFont { get; private set; }

    public static void Init(IUiBuilder ui)
    {
        HeaderFont = ui.FontAtlas.NewDelegateFontHandle(e => e.OnPreBuild(tk => tk.AddDalamudDefaultFont(UiBuilder.DefaultFontSizePx * 1.6f)));
        TitleFont = ui.FontAtlas.NewDelegateFontHandle(e => e.OnPreBuild(tk => tk.AddDalamudDefaultFont(UiBuilder.DefaultFontSizePx * 1.12f)));
        IconFont = ui.IconFontFixedWidthHandle;
    }

    public static void Dispose()
    {
        HeaderFont?.Dispose();
        TitleFont?.Dispose();
        HeaderFont = TitleFont = null;
        IconFont = null;
    }

    public static void Push()
    {
        foreach (var (col, value) in Colors) ImGui.PushStyleColor(col, value);
        foreach (var (v, value) in Floats) ImGui.PushStyleVar(v, value);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(14f, 12f));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8f, 7f));
    }

    public static void Pop()
    {
        ImGui.PopStyleVar(Floats.Length + 2);
        ImGui.PopStyleColor(Colors.Length);
    }

    // Cards: a rounded panel drawn behind whatever is between BeginCard and EndCard.

    private const float CardPadding = 14f;
    private static Vector2 cardStart;
    private static float cardWidth;

    public static void BeginCard()
    {
        var draw = ImGui.GetWindowDrawList();
        draw.ChannelsSplit(2);
        draw.ChannelsSetCurrent(1);
        cardStart = ImGui.GetCursorScreenPos();
        cardWidth = ImGui.GetContentRegionAvail().X;
        ImGui.Dummy(new Vector2(0f, CardPadding - ImGui.GetStyle().ItemSpacing.Y));
        ImGui.Indent(CardPadding);
        ImGui.BeginGroup();
    }

    public static void EndCard()
    {
        ImGui.EndGroup();
        ImGui.Unindent(CardPadding);
        ImGui.Dummy(new Vector2(0f, CardPadding - ImGui.GetStyle().ItemSpacing.Y));
        var end = new Vector2(cardStart.X + cardWidth, ImGui.GetItemRectMax().Y);
        var draw = ImGui.GetWindowDrawList();
        draw.ChannelsSetCurrent(0);
        draw.AddRectFilled(cardStart, end, ImGui.GetColorU32(CardBg), 8f);
        draw.AddRect(cardStart, end, ImGui.GetColorU32(CardBorder), 8f, ImDrawFlags.None, 1f);
        draw.ChannelsMerge();
        ImGui.Spacing();
    }

    /// <summary>The inside width of the current card (for right-aligned controls and wrapping).</summary>
    public static float CardInnerWidth => cardWidth - 2f * CardPadding;

    /// <summary>A small, dimmed heading above a card.</summary>
    public static void SectionTitle(string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, TextDim);
        ImGui.TextUnformatted(text.ToUpperInvariant());
        ImGui.PopStyleColor();
    }

    /// <summary>
    /// A setting inside a card: its title with a short description under it on the left, a toggle
    /// switch on the right, centred on the pair. Returns true when it was switched.
    /// </summary>
    public static bool SwitchRow(string title, string description, ref bool value)
    {
        var width = CardInnerWidth;
        var switchSize = SwitchSize();
        var start = ImGui.GetCursorScreenPos();
        var textWidth = width - switchSize.X - 24f;

        ImGui.BeginGroup();
        using (TitleFont?.Push()) ImGui.TextUnformatted(title);
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + textWidth);
        ImGui.PushStyleColor(ImGuiCol.Text, TextDim);
        ImGui.TextWrapped(description);
        ImGui.PopStyleColor();
        ImGui.PopTextWrapPos();
        ImGui.EndGroup();
        var end = ImGui.GetItemRectMax();

        // The switch, right-aligned and vertically centred on the title and description.
        var after = ImGui.GetCursorScreenPos();
        ImGui.SetCursorScreenPos(new Vector2(start.X + width - switchSize.X, (start.Y + end.Y) * 0.5f - ImGui.GetFrameHeight() * 0.5f));
        var changed = Switch("##" + title, ref value);
        ImGui.SetCursorScreenPos(after);
        return changed;
    }

    /// <summary>
    /// A compact setting: its title with a one-line description under it, a switch on the right.
    /// Uses the regular font for both, for pages with many settings.
    /// </summary>
    public static bool CompactSwitchRow(string title, string description, ref bool value)
    {
        var width = CardInnerWidth;
        var switchSize = SwitchSize();
        var start = ImGui.GetCursorScreenPos();
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8f, 1f));
        ImGui.BeginGroup();
        ImGui.TextUnformatted(title);
        ImGui.PushStyleColor(ImGuiCol.Text, TextDim);
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width - switchSize.X - 16f);
        ImGui.TextWrapped(description);
        ImGui.PopTextWrapPos();
        ImGui.PopStyleColor();
        ImGui.EndGroup();
        ImGui.PopStyleVar();
        var end = ImGui.GetItemRectMax();
        var after = ImGui.GetCursorScreenPos();
        ImGui.SetCursorScreenPos(new Vector2(start.X + width - switchSize.X, (start.Y + end.Y) * 0.5f - ImGui.GetFrameHeight() * 0.5f));
        var changed = Switch("##" + title, ref value);
        ImGui.SetCursorScreenPos(after);
        return changed;
    }

    /// <summary>A thin line across the card, with less space around it than <see cref="RowSeparator"/>.</summary>
    public static void ThinSeparator()
    {
        var p = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddLine(p, p + new Vector2(CardInnerWidth, 0f), ImGui.GetColorU32(CardBorder), 1f);
        ImGui.Dummy(new Vector2(0f, 1f));
    }

    /// <summary>A thin line across the card between two settings.</summary>
    public static void RowSeparator()
    {
        ImGui.Dummy(new Vector2(0f, 2f));
        var p = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddLine(p, p + new Vector2(CardInnerWidth, 0f), ImGui.GetColorU32(CardBorder), 1f);
        ImGui.Dummy(new Vector2(0f, 4f));
    }

    // Toggle switches, with the knob sliding over a few frames.

    private static readonly Dictionary<string, float> SwitchAnim = [];

    private static Vector2 SwitchSize()
    {
        var h = ImGui.GetFrameHeight() * 0.95f;
        return new Vector2(h * 1.85f, h);
    }

    public static bool Switch(string id, ref bool value)
    {
        var size = SwitchSize();
        var pos = ImGui.GetCursorScreenPos() + new Vector2(0f, (ImGui.GetFrameHeight() - size.Y) * 0.5f);
        var clicked = ImGui.InvisibleButton(id, new Vector2(size.X, ImGui.GetFrameHeight()));
        if (clicked) value = !value;
        var hovered = ImGui.IsItemHovered();

        var target = value ? 1f : 0f;
        if (!SwitchAnim.TryGetValue(id, out var t)) t = target;
        t += (target - t) * MathF.Min(1f, ImGui.GetIO().DeltaTime * 14f);
        if (MathF.Abs(target - t) < 0.001f) t = target;
        SwitchAnim[id] = t;

        var off = hovered ? FrameHover : SwitchOff;
        var on = hovered ? AccentHover : Accent;
        var bg = Vector4.Lerp(off, on, t);
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(pos, pos + size, ImGui.GetColorU32(bg), size.Y * 0.5f);
        var radius = size.Y * 0.5f - 2.5f;
        var center = pos + new Vector2(size.Y * 0.5f + t * (size.X - size.Y), size.Y * 0.5f);
        draw.AddCircleFilled(center, radius, ImGui.GetColorU32(new Vector4(1f, 1f, 1f, 1f)));
        return clicked;
    }

    private static Vector4 Rgb(int r, int g, int b) => new(r / 255f, g / 255f, b / 255f, 1f);

    /// <summary>
    /// A sidebar entry: an icon and a name, a rounded highlight with an accent bar while selected,
    /// a softer one under the mouse. Returns true when clicked.
    /// </summary>
    public static bool NavItem(string id, string icon, string text, bool selected)
    {
        var pos = ImGui.GetCursorScreenPos();
        var size = new Vector2(ImGui.GetContentRegionAvail().X, ImGui.GetFrameHeight() + 10f);
        var clicked = ImGui.InvisibleButton(id, size);
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();

        if (selected)
        {
            draw.AddRectFilled(pos, pos + size, ImGui.GetColorU32(AccentDark), 7f);
            draw.AddRectFilled(pos + new Vector2(0f, 7f), pos + new Vector2(3f, size.Y - 7f), ImGui.GetColorU32(Accent), 2f);
        }
        else if (hovered)
        {
            draw.AddRectFilled(pos, pos + size, ImGui.GetColorU32(FrameHover), 7f);
        }

        var color = ImGui.GetColorU32(selected || hovered ? Text : TextDim);
        float iconWidth;
        using (IconFont?.Push())
        {
            var iconSize = ImGui.CalcTextSize(icon);
            iconWidth = MathF.Max(iconSize.X, 18f);
            draw.AddText(pos + new Vector2(14f, (size.Y - iconSize.Y) * 0.5f), selected ? ImGui.GetColorU32(AccentHover) : color, icon);
        }
        var textSize = ImGui.CalcTextSize(text);
        draw.AddText(pos + new Vector2(14f + iconWidth + 10f, (size.Y - textSize.Y) * 0.5f), color, text);
        return clicked;
    }

    /// <summary>
    /// A small heading above a card, with an optional link on the right of its line (like
    /// "Reset"). Returns true when the link was clicked.
    /// </summary>
    public static bool SectionTitle(string text, string action)
    {
        var x = ImGui.GetCursorPosX();
        var width = ImGui.GetContentRegionAvail().X;
        SectionTitle(text);
        ImGui.SameLine(x + width - ImGui.CalcTextSize(action).X);
        var pos = ImGui.GetCursorScreenPos();
        var size = ImGui.CalcTextSize(action);
        var clicked = ImGui.InvisibleButton("##" + text + action, size);
        var hovered = ImGui.IsItemHovered();
        ImGui.GetWindowDrawList().AddText(pos, ImGui.GetColorU32(hovered ? AccentHover : TextDim), action);
        return clicked;
    }

    /// <summary>
    /// A setting without a switch: its title and a dimmed description, the full width of the card.
    /// </summary>
    public static void Label(string title, string description)
    {
        using (TitleFont?.Push()) ImGui.TextUnformatted(title);
        if (description.Length == 0) return;
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + CardInnerWidth);
        ImGui.PushStyleColor(ImGuiCol.Text, TextDim);
        ImGui.TextWrapped(description);
        ImGui.PopStyleColor();
        ImGui.PopTextWrapPos();
    }

    /// <summary>
    /// A row of options of which one is chosen (a segmented control). Returns true when the
    /// choice changed.
    /// </summary>
    public static bool Segmented(string id, string[] options, ref int selected)
    {
        var changed = false;
        var draw = ImGui.GetWindowDrawList();
        var height = ImGui.GetFrameHeight();
        var start = ImGui.GetCursorScreenPos();
        var widths = new float[options.Length];
        var total = 0f;
        for (var i = 0; i < options.Length; i++)
        {
            widths[i] = ImGui.CalcTextSize(options[i]).X + 24f;
            total += widths[i];
        }
        draw.AddRectFilled(start, start + new Vector2(total + 4f, height), ImGui.GetColorU32(Frame), height * 0.5f);

        var x = start.X + 2f;
        for (var i = 0; i < options.Length; i++)
        {
            ImGui.SetCursorScreenPos(new Vector2(x, start.Y));
            if (ImGui.InvisibleButton(id + i, new Vector2(widths[i], height)) && selected != i)
            {
                selected = i;
                changed = true;
            }
            var hovered = ImGui.IsItemHovered();
            var min = new Vector2(x, start.Y + 2f);
            var max = new Vector2(x + widths[i], start.Y + height - 2f);
            if (selected == i) draw.AddRectFilled(min, max, ImGui.GetColorU32(Accent), (height - 4f) * 0.5f);
            else if (hovered) draw.AddRectFilled(min, max, ImGui.GetColorU32(FrameHover), (height - 4f) * 0.5f);
            var textSize = ImGui.CalcTextSize(options[i]);
            draw.AddText(new Vector2(x + (widths[i] - textSize.X) * 0.5f, start.Y + (height - textSize.Y) * 0.5f),
                ImGui.GetColorU32(selected == i ? AccentText : hovered ? Text : TextDim), options[i]);
            x += widths[i];
        }
        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(total + 4f, height));
        return changed;
    }

    /// <summary>
    /// A larger segmented control whose options each have an icon in front of their name (for
    /// switching between the main views of a window). Returns true when the choice changed.
    /// </summary>
    public static bool IconSegmented(string id, string[] icons, string[] options, ref int selected)
    {
        var changed = false;
        var draw = ImGui.GetWindowDrawList();
        var height = ImGui.GetFrameHeight() + 10f;
        var start = ImGui.GetCursorScreenPos();

        var iconSizes = new Vector2[options.Length];
        using (IconFont?.Push())
            for (var i = 0; i < options.Length; i++) iconSizes[i] = ImGui.CalcTextSize(icons[i]);

        var widths = new float[options.Length];
        var total = 0f;
        for (var i = 0; i < options.Length; i++)
        {
            widths[i] = iconSizes[i].X + 8f + ImGui.CalcTextSize(options[i]).X + 36f;
            total += widths[i];
        }
        draw.AddRectFilled(start, start + new Vector2(total + 6f, height), ImGui.GetColorU32(Frame), height * 0.5f);

        var x = start.X + 3f;
        for (var i = 0; i < options.Length; i++)
        {
            ImGui.SetCursorScreenPos(new Vector2(x, start.Y));
            if (ImGui.InvisibleButton(id + i, new Vector2(widths[i], height)) && selected != i)
            {
                selected = i;
                changed = true;
            }
            var hovered = ImGui.IsItemHovered();
            var min = new Vector2(x, start.Y + 3f);
            var max = new Vector2(x + widths[i], start.Y + height - 3f);
            if (selected == i) draw.AddRectFilled(min, max, ImGui.GetColorU32(Accent), (height - 6f) * 0.5f);
            else if (hovered) draw.AddRectFilled(min, max, ImGui.GetColorU32(FrameHover), (height - 6f) * 0.5f);

            var color = ImGui.GetColorU32(selected == i ? AccentText : hovered ? Text : TextDim);
            var textSize = ImGui.CalcTextSize(options[i]);
            var contentX = x + 18f;
            using (IconFont?.Push())
                draw.AddText(new Vector2(contentX, start.Y + (height - iconSizes[i].Y) * 0.5f), color, icons[i]);
            draw.AddText(new Vector2(contentX + iconSizes[i].X + 8f, start.Y + (height - textSize.Y) * 0.5f), color, options[i]);
            x += widths[i];
        }
        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(total + 6f, height));
        return changed;
    }

    /// <summary>A rounded button in the accent colour, for the main action of a card.</summary>
    public static bool AccentButton(string label) => AccentButton(label, 0f);

    /// <summary>The accent button at a set width (0: fits its label), so buttons in a column line up.</summary>
    public static bool AccentButton(string label, float width)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, Accent);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, AccentHover);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, AccentDark);
        ImGui.PushStyleColor(ImGuiCol.Text, AccentText);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(12f, 5f));
        var clicked = ImGui.Button(label, new Vector2(width, 0f));
        ImGui.PopStyleVar();
        ImGui.PopStyleColor(4);
        return clicked;
    }

    /// <summary>A rounded button in the card's frame colour, for secondary actions.</summary>
    public static bool Button(string label)
    {
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(12f, 5f));
        var clicked = ImGui.Button(label);
        ImGui.PopStyleVar();
        return clicked;
    }

    /// <summary>
    /// A value with a box to type it exactly and a slider to drag it, plus a reset link back to
    /// its default. Returns true when the value changed; <paramref name="committed"/> is true when
    /// an edit is finished (the moment to save).
    /// </summary>
    public static bool ValueSlider(string id, ref float value, float min, float max, float defaultValue, string format, out bool committed)
    {
        committed = false;
        var changed = false;
        var typed = value;
        ImGui.SetNextItemWidth(64f);
        if (ImGui.InputFloat(id + "_box", ref typed, 0f, 0f, format))
        {
            value = Math.Clamp(typed, min, max);
            changed = true;
        }
        committed |= ImGui.IsItemDeactivatedAfterEdit();
        ImGui.SameLine();
        var resetText = "Reset";
        var resetWidth = ImGui.CalcTextSize(resetText).X;
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - resetWidth - 12f);
        ImGui.PushStyleColor(ImGuiCol.Text, Vector4.Zero);
        changed |= ImGui.SliderFloat(id, ref value, min, max, format);
        ImGui.PopStyleColor();
        committed |= ImGui.IsItemDeactivatedAfterEdit();
        ImGui.SameLine();
        var pos = ImGui.GetCursorScreenPos() + new Vector2(0f, ImGui.GetStyle().FramePadding.Y);
        if (ImGui.InvisibleButton(id + "_reset", new Vector2(resetWidth, ImGui.GetFrameHeight())))
        {
            value = defaultValue;
            changed = committed = true;
        }
        var hovered = ImGui.IsItemHovered();
        if (hovered) ImGui.SetTooltip($"Back to the default ({defaultValue.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)})");
        ImGui.GetWindowDrawList().AddText(pos, ImGui.GetColorU32(hovered ? AccentHover : TextDim), resetText);
        return changed;
    }
}
