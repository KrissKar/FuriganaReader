using System;
using Dalamud.Configuration;

namespace FuriganaReader;

[Serializable]
public class Configuration : IPluginConfiguration
{
    /// <summary>A fresh configuration with every setting at its default. Used by the reset buttons.</summary>
    public static readonly Configuration Defaults = new();

    public int Version { get; set; } = 1;

    // Furigana drawn over the game's own text.
    public bool InlineEnabled { get; set; } = true;

    /// <summary>Draw the furigana in the same color (and outline) as the text it sits on.</summary>
    public bool InlineMatchColors { get; set; } = true;

    /// <summary>Size of the furigana in pixels (it grows with the text on very large text).</summary>
    public float InlineMinSize { get; set; } = 12.5f;

    /// <summary>Tuning: moves furigana up (negative) or down (positive), as a fraction of the text size.</summary>
    public float InlineVerticalOffset { get; set; } = 0f;

    /// <summary>Debug: outline each text node and each kanji word that gets furigana.</summary>
    public bool ShowInlineBoxes { get; set; } = false;

    /// <summary>Give tooltip descriptions extra line spacing so the furigana has room.</summary>
    public bool FuriganaTooltips { get; set; } = true;

    /// <summary>Furigana on the name billboards above characters.</summary>
    public bool NameplateFurigana { get; set; } = true;

    /// <summary>Show the English meanings of a word while the mouse is over it.</summary>
    public bool WordMeanings { get; set; } = true;

    /// <summary>Look of the meaning box: 0 = the game's banner artwork, 1 = a simple dark box.</summary>
    public int MeaningBoxStyle { get; set; } = 0;

    /// <summary>Kanji marked as learned in the Kanji List window. Words made only of these get no furigana.</summary>
    public string LearnedKanji { get; set; } = string.Empty;

    /// <summary>Which Kanji List to open: 0 = plugin window (sharp text, free layout), 1 = game window (native look, game scale menu).</summary>
    public int KanjiListStyle { get; set; } = 0;

    /// <summary>Set once the game-window Kanji List has been reset to 100% after its size changed.</summary>
    public bool KanjiListScaleReset { get; set; } = false;

    /// <summary>Size of the Kanji List window: everything in it is drawn this many times larger.</summary>
    public float KanjiWindowZoom { get; set; } = 1f;



    /// <summary>Debug: log how the game measured each piece of text (see /xllog).</summary>
    public bool LogMeasurements { get; set; } = false;

    // Hover popup.
    public bool HoverEnabled { get; set; } = false;

    /// <summary>Key that must be held to show the popup: 0 nothing, 1 Ctrl, 2 Shift, 3 Alt.</summary>
    public int HoverModifier { get; set; } = 0;

    public bool ShowHitBoxes { get; set; } = false;

    /// <summary>Size of the popup text compared to the default font.</summary>
    public float PopupTextSize { get; set; } = 1.2f;

    /// <summary>Size of the furigana in the hover popup compared to the popup text.</summary>
    public float FuriganaSize { get; set; } = 0.5f;

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);

    // Reset helpers. Each one restores a group of settings and saves.

    public void ResetInline()
    {
        var d = Defaults;
        InlineEnabled = d.InlineEnabled;
        InlineMatchColors = d.InlineMatchColors;
        InlineMinSize = d.InlineMinSize;
        FuriganaTooltips = d.FuriganaTooltips;
        NameplateFurigana = d.NameplateFurigana;
        WordMeanings = d.WordMeanings;
        MeaningBoxStyle = d.MeaningBoxStyle;
        Save();
    }

    public void ResetHover()
    {
        var d = Defaults;
        HoverEnabled = d.HoverEnabled;
        HoverModifier = d.HoverModifier;
        Save();
    }

    public void ResetDebug()
    {
        ResetHover();

        var d = Defaults;
        ShowInlineBoxes = d.ShowInlineBoxes;
        InlineVerticalOffset = d.InlineVerticalOffset;
        LogMeasurements = d.LogMeasurements;
        ShowHitBoxes = d.ShowHitBoxes;
        PopupTextSize = d.PopupTextSize;
        FuriganaSize = d.FuriganaSize;
        Save();
    }

    public void ResetAll()
    {
        ResetInline();
        ResetDebug(); // includes the hover popup settings
    }
}
