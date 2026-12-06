using System;
using System.Collections.Generic;
using System.Text;
using Dalamud.Game.Config;
using Lumina.Excel.Sheets;

namespace FuriganaReader.Core;

/// <summary>
/// Cleans game text like <see cref="TextUtil.Clean"/> (but keeps icon glyphs), and also keeps the colour that the text's
/// own colour codes give each character (the game colours single words, such as green labels or
/// item names, with codes inside the text instead of with the node's colour).
/// </summary>
internal static class ColoredText
{
    // Macro codes, as written after the 0x02 that starts a payload.
    private const byte NewLine = 0x10;
    private const byte Color = 0x13;          // raw colour, 0xAARRGGBB
    private const byte EdgeColor = 0x14;      // raw outline colour
    private const byte ColorType = 0x48;      // colour from the UIColor sheet
    private const byte EdgeColorType = 0x49;  // outline colour from the UIColor sheet

    private const byte StackColor = 0xEC;     // "go back to the previous colour"

    /// <summary>
    /// The cleaned text, and per character its text colour and outline colour packed like
    /// ImGui colours (0 = no colour code, use the node's own colour). The arrays are null when the
    /// text has no colour codes at all.
    /// </summary>
    public static string Clean(ReadOnlySpan<byte> raw, out uint[]? colors, out uint[]? edges)
    {
        var sb = new StringBuilder(raw.Length);
        var fg = new List<uint>(raw.Length);
        var eg = new List<uint>(raw.Length);
        var fgStack = new List<uint>();
        var egStack = new List<uint>();
        var anyColor = false;

        var i = 0;
        var runStart = 0;
        while (i <= raw.Length)
        {
            if (i < raw.Length && raw[i] != 0x02)
            {
                i++;
                continue;
            }

            // Plain text up to here.
            AppendText(raw[runStart..i], sb, fg, eg, Top(fgStack), Top(egStack));
            if (i >= raw.Length) break;

            // A payload: 0x02, type, length, data, 0x03.
            var p = i + 1;
            if (p >= raw.Length) break;
            var type = raw[p++];
            if (!ReadInt(raw, ref p, out var length, out _) || p + (int)length > raw.Length)
                break; // broken payload: stop, keep what was read

            var data = raw.Slice(p, (int)length);
            p += (int)length;
            if (p < raw.Length && raw[p] == 0x03) p++;

            switch (type)
            {
                case NewLine:
                    Append('\n', sb, fg, eg, Top(fgStack), Top(egStack));
                    break;
                case Color:
                    anyColor |= Touch(fgStack, data, raw: true);
                    break;
                case EdgeColor:
                    anyColor |= Touch(egStack, data, raw: true);
                    break;
                case ColorType:
                    anyColor |= Touch(fgStack, data, raw: false);
                    break;
                case EdgeColorType:
                    anyColor |= Touch(egStack, data, raw: false);
                    break;
            }

            i = p;
            runStart = p;
        }

        // Same trimming as string.Trim().
        var s = sb.ToString();
        var start = 0;
        var end = s.Length;
        while (start < end && char.IsWhiteSpace(s[start])) start++;
        while (end > start && char.IsWhiteSpace(s[end - 1])) end--;

        if (!anyColor)
        {
            colors = null;
            edges = null;
        }
        else
        {
            colors = fg.GetRange(start, end - start).ToArray();
            edges = eg.GetRange(start, end - start).ToArray();
        }

        return s[start..end];
    }

    private static uint Top(List<uint> stack) => stack.Count > 0 ? stack[^1] : 0u;

    // Pushes a colour, or pops back to the previous one. True when a colour was pushed.
    private static bool Touch(List<uint> stack, ReadOnlySpan<byte> data, bool raw)
    {
        var p = 0;
        if (!ReadInt(data, ref p, out var value, out var pop) || pop || value == 0)
        {
            if (stack.Count > 0) stack.RemoveAt(stack.Count - 1);
            return false;
        }

        var color = raw ? FromArgb(value) : UiColors.Get(value);
        stack.Add(color);
        return color != 0;
    }

    // 0xAARRGGBB to an ImGui colour. A colour written without alpha is opaque.
    private static uint FromArgb(uint v)
    {
        var a = (v >> 24) & 0xFF;
        if (a == 0) a = 0xFF;
        var r = (v >> 16) & 0xFF;
        var g = (v >> 8) & 0xFF;
        var b = v & 0xFF;
        return (a << 24) | (b << 16) | (g << 8) | r;
    }

    // The game's packed numbers: one byte for small values, or a marker byte saying which of the
    // following bytes are present.
    private static bool ReadInt(ReadOnlySpan<byte> d, ref int p, out uint value, out bool stackPop)
    {
        value = 0;
        stackPop = false;
        if (p >= d.Length) return false;

        var m = d[p++];
        if (m == StackColor)
        {
            stackPop = true;
            return true;
        }

        if (m >= 0x01 && m < 0xD0)
        {
            value = (uint)(m - 1);
            return true;
        }

        if (m >= 0xF0 && m <= 0xFE)
        {
            var mask = (m + 1) & 0x0F;
            for (var bit = 3; bit >= 0; bit--)
            {
                value <<= 8;
                if ((mask & (1 << bit)) == 0) continue;
                if (p >= d.Length) return false;
                value |= d[p++];
            }

            return true;
        }

        return false; // expressions (player names, parameters): not a plain number
    }

    // Decodes plain text and keeps the same characters TextUtil.Clean keeps.
    private static void AppendText(ReadOnlySpan<byte> bytes, StringBuilder sb, List<uint> fg, List<uint> eg, uint c, uint e)
    {
        if (bytes.Length == 0) return;

        var text = Encoding.UTF8.GetString(bytes);
        for (var k = 0; k < text.Length; k++)
        {
            var ch = text[k];
            if (ch == '\r')
            {
                if (k + 1 < text.Length && text[k + 1] == '\n') continue; // \r\n counts once
                ch = '\n';
            }

            Append(ch, sb, fg, eg, c, e);
        }
    }

    // Unlike TextUtil.Clean, the game's icon glyphs (target markers, gil and so on) are kept: they take
    // up room on screen, and without them everything after an icon is measured too far left.
    // FuriganaService ignores them when working out readings.
    private static void Append(char ch, StringBuilder sb, List<uint> fg, List<uint> eg, uint c, uint e)
    {
        if (ch != '\n' && char.IsControl(ch)) return;

        sb.Append(ch);
        fg.Add(c);
        eg.Add(e);
    }
}

/// <summary>Colours of the UIColor sheet for the UI theme the player uses, as ImGui colours.</summary>
internal static class UiColors
{
    private static Dictionary<uint, uint>? table;
    private static uint tableTheme = uint.MaxValue;

    public static uint Get(uint row)
    {
        Plugin.GameConfig.TryGet(SystemConfigOption.ColorThemeType, out uint theme);

        if (table == null || theme != tableTheme)
        {
            table = Load(theme);
            tableTheme = theme;
        }

        return table.TryGetValue(row, out var color) ? color : 0u;
    }

    private static Dictionary<uint, uint> Load(uint theme)
    {
        var result = new Dictionary<uint, uint>();
        var sheet = Plugin.DataManager.GetExcelSheet<UIColor>();

        foreach (var row in sheet)
        {
            // 0 dark, 1 light, 2 classic FF, 3 clear blue (other themes fall back to dark).
            var rgba = theme switch
            {
                1 => row.Light,
                2 => row.ClassicFF,
                3 => row.ClearBlue,
                _ => row.Dark,
            };

            // RGBA to an ImGui colour.
            var r = (rgba >> 24) & 0xFF;
            var g = (rgba >> 16) & 0xFF;
            var b = (rgba >> 8) & 0xFF;
            var a = rgba & 0xFF;
            if (a == 0) continue;
            result[row.RowId] = (a << 24) | (b << 16) | (g << 8) | r;
        }

        return result;
    }
}
