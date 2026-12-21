using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace FuriganaReader.Core;

/// <summary>An example kanji for a radical: how it is read and what it means.</summary>
public sealed record RadicalExample(string Kanji, string Reading, string Meaning);

/// <summary>
/// One of the 321 radicals of Kanji alive: the 214 classical radicals and their variants (氵 for 水).
/// Text is the character drawn (in the radicals font); Plain is the radical as an ordinary kanji,
/// for searching. Position is where it sits (hen, tsukuri, kanmuri, ashi, tare, nyou, or a kind of
/// kamae), empty when it stands on its own. Base is the radical it is a variant of, or itself.
/// </summary>
public sealed class Radical
{
    public required int Number { get; init; }
    public required string Text { get; init; }
    public required string Plain { get; init; }
    public required int Strokes { get; init; }
    public required string Meaning { get; init; }
    public required string Reading { get; init; }
    public required string Romaji { get; init; }
    public required string Position { get; init; }
    public required bool Important { get; init; }
    public Radical Base { get; set; } = null!;

    /// <summary>The kind of words it brings to a kanji (from its base radical).</summary>
    public string Category { get; set; } = string.Empty;

    /// <summary>What it first depicted (from its base radical).</summary>
    public string Depicted { get; set; } = string.Empty;

    public List<RadicalExample> Examples { get; } = new();

    /// <summary>Its base radical and all of that radical's variants, the base first.</summary>
    public List<Radical> Family { get; set; } = new();
}

/// <summary>The radicals of the Radicals window, loaded from Data/radicals.tsv (Tools/make_radicals.py).</summary>
public sealed class RadicalList
{
    private Task? loading;
    private readonly List<Radical> all = new();

    public bool Ready { get; private set; }
    public string? Error { get; private set; }

    /// <summary>All 321, in Kanji alive's order (by strokes, each radical followed by its variants).</summary>
    public IReadOnlyList<Radical> All => all;

    /// <summary>The characters to draw with the radicals font (the radicals themselves).</summary>
    public IReadOnlyList<char> RadicalCharacters { get; private set; } = Array.Empty<char>();

    /// <summary>The other characters the window shows: readings, example kanji and their readings.</summary>
    public IReadOnlyList<char> TextCharacters { get; private set; } = Array.Empty<char>();

    public void EnsureLoading() => loading ??= Task.Run(Load);

    private void Load()
    {
        try
        {
            var byNumber = new Dictionary<int, Radical>();
            var baseOf = new Dictionary<Radical, int>();
            using var reader = DataFiles.OpenText("radicals.tsv");
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                var f = line.Split('\t');
                if (f[0] == "R" && f.Length >= 11 && int.TryParse(f[1], out var number) && int.TryParse(f[4], out var strokes))
                {
                    var radical = new Radical
                    {
                        Number = number, Text = f[2], Plain = f[3], Strokes = strokes, Meaning = f[5],
                        Reading = f[6], Romaji = f[7], Position = f[8], Important = f[9] == "1",
                    };
                    all.Add(radical);
                    byNumber[number] = radical;
                    if (int.TryParse(f[10], out var baseNumber)) baseOf[radical] = baseNumber;
                }
                else if (f[0] == "N" && f.Length >= 4 && int.TryParse(f[1], out var n) && byNumber.TryGetValue(n, out var noted))
                {
                    noted.Category = f[2];
                    noted.Depicted = f[3];
                }
                else if (f[0] == "E" && f.Length >= 5 && int.TryParse(f[1], out var e) && byNumber.TryGetValue(e, out var withExample))
                {
                    withExample.Examples.Add(new RadicalExample(f[2], f[3], f[4]));
                }
            }

            foreach (var r in all)
                r.Base = baseOf.TryGetValue(r, out var b) && byNumber.TryGetValue(b, out var baseRadical) ? baseRadical : r;
            foreach (var family in all.GroupBy(r => r.Base))
            {
                var members = family.OrderBy(r => r == family.Key ? 0 : 1).ThenBy(r => r.Number).ToList();
                foreach (var r in members)
                {
                    r.Family = members;
                    if (r.Category.Length == 0) r.Category = family.Key.Category;
                    if (r.Depicted.Length == 0) r.Depicted = family.Key.Depicted;
                }
            }

            RadicalCharacters = all.SelectMany(r => r.Text).Distinct().ToArray();
            TextCharacters = all.SelectMany(r => r.Reading + r.Plain)
                .Concat(all.SelectMany(r => r.Examples).SelectMany(x => x.Kanji + x.Reading))
                .Distinct().ToArray();
            Ready = true;
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            Plugin.Log.Error(ex, "[Furigana] could not load the radicals");
        }
    }
}
