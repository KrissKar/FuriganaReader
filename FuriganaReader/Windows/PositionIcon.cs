using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace FuriganaReader.Windows;

/// <summary>
/// A small square showing where a radical sits in a kanji: its place gold, the rest dark (used by
/// the Radicals window and the study guideline).
/// </summary>
public static class PositionIcon
{
    /// <summary>
    /// Draws a square showing where a radical sits: hen, tsukuri, kanmuri, ashi, tare, nyou, or a
    /// kind of kamae; anything else is the full form (the whole square).
    /// </summary>
    public static void Draw(ImDrawListPtr draw, Vector2 pos, float size, string position)
    {
        var rounding = size * 0.15f;
        draw.AddRectFilled(pos, pos + new Vector2(size), ImGui.GetColorU32(Theme.CardBg), rounding);
        draw.AddRect(pos, pos + new Vector2(size), ImGui.GetColorU32(Theme.CardBorder), rounding, ImDrawFlags.None, 1f);

        var m = size * 0.12f;            // margin inside the square
        var t = size * 0.24f;            // thickness of a side
        var lo = m;
        var hi = size - m;
        var gold = ImGui.GetColorU32(Theme.Accent);
        void Fill(float x0, float y0, float x1, float y1) =>
            draw.AddRectFilled(pos + new Vector2(x0, y0), pos + new Vector2(x1, y1), gold, size * 0.06f);

        switch (position)
        {
            case "hen": Fill(lo, lo, size * 0.45f, hi); break;
            case "tsukuri": Fill(size * 0.55f, lo, hi, hi); break;
            case "kanmuri": Fill(lo, lo, hi, size * 0.42f); break;
            case "ashi": Fill(lo, size * 0.58f, hi, hi); break;
            case "tare": Fill(lo, lo, hi, lo + t); Fill(lo, lo, lo + t, hi); break;
            case "nyou": Fill(lo, lo, lo + t, hi); Fill(lo, hi - t, hi, hi); break;
            case "mongamae":
            case "keigamae": Fill(lo, lo, hi, lo + t); Fill(lo, lo, lo + t, hi); Fill(hi - t, lo, hi, hi); break;
            case "hakogamae": Fill(lo, lo, hi, lo + t); Fill(lo, lo, lo + t, hi); Fill(lo, hi - t, hi, hi); break;
            case "tsutsumigamae":
            case "kigamae": Fill(lo, lo, hi, lo + t); Fill(hi - t, lo, hi, hi); break;
            case "gyougamae": Fill(lo, lo, size * 0.36f, hi); Fill(size * 0.64f, lo, hi, hi); break;
            case "kamae":
            case "kunigamae": Fill(lo, lo, hi, lo + t); Fill(lo, hi - t, hi, hi); Fill(lo, lo, lo + t, hi); Fill(hi - t, lo, hi, hi); break;
            default: Fill(lo, lo, hi, hi); break; // the full form: the whole kanji
        }
    }
}
