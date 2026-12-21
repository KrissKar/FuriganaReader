using System;
using System.Collections.Generic;
using System.Linq;

namespace FuriganaReader.Core;

/// <summary>One release: its version and what changed, newest first in <see cref="Changelog.Entries"/>.</summary>
public sealed record ChangelogEntry(Version Version, string Title, string[] Changes);

/// <summary>
/// What changed in each release, for the "What's new" window. Add an entry at the top for every
/// release; the window shows the entries newer than the version the player last saw.
/// </summary>
public static class Changelog
{
    public static readonly ChangelogEntry[] Entries =
    [
        new(new Version(0, 9, 7), "Kanji parts",
        [
            "Kanji List: each kanji now shows the parts it is drawn from, with what each part means: 休 is a person 亻 next to a tree 木.",
            "Learn: a new Radicals section with all 214 radicals and their variants. Click one to see its reading and meaning, its variants and where they sit in a kanji, the kind of words it creates, what it first depicted, and common kanji that use it.",
            "Radicals: a Study Guideline next to the search explains how radicals give clues to a kanji's meaning, the places they sit in a kanji, and which radicals to learn first.",
            "Kanji List: a Study Guideline right of the search explains what kanji are made of, the four kinds of kanji, and how to find the meaning and guess the reading of a kanji you have never seen.",
            "Kanji List: the new 部 Radicals button left of the search opens every part, by stroke count, in a panel on the left of the window (in both window styles). Click the parts you see in a kanji and the list shows the kanji that have them all, so you can find one without knowing its reading or meaning.",
            "Kanji List and Radicals: tighter grids, with the tiles closer together, and square stroke buttons.",
        ]),
        new(new Version(0, 9, 6), "Vocabulary",
        [
            "Learn: a new Vocabulary section with the JLPT words, N5 to N1 (about 8,000 words), written in kana first so you can learn words before their kanji.",
            "Each word shows its romaji, its kanji spelling, what kind of word it is and its main meaning. Hide the romaji or the kanji to test yourself.",
            "Search in kana, romaji or English, filter by type (nouns, verbs, adjectives, adverbs, expressions, counters and more), and sort in kana order or by level. Numbers list in counting order.",
            "Right-click a word to mark it as learned. Each level shows how many of its words you know, \"Hide learned\" hides them, and Ctrl-click marks a whole level.",
            "Click a kanji in a word's spelling to open it in the Kanji List.",
            "Smaller download: the plugin's data is packed tighter, so the plugin and its updates are about 30% smaller.",
        ]),
        new(new Version(0, 9, 5), "Kanji list fixes",
        [
            "Kanji list (plugin window): fixed the window flickering with a scrollbar at some sizes.",
            "Kanji list (plugin window): the kanji no longer grow when one is opened.",
        ]),
        new(new Version(0, 9, 4), "Particles",
        [
            "Learn: a new Particles section with the 15 most common particles (は, が, を, に, で and more), each with what it does and example sentences. Open it from the Learn page in settings.",
            "Every example is broken into its pieces, the particle picked out in gold, so you can see how the sentence is put together.",
            "This \"What's new\" window, shown once after each update. Open it again from the version under the plugin's name in settings.",
        ]),
        new(new Version(0, 9, 3), "Kana charts",
        [
            "Learn: hiragana and katakana charts (gojūon, dakuten and yōon), laid out the Japanese way, top to bottom and right to left.",
            "Click a kana to see it large, how it is read and an example word. Hide the romaji to test yourself.",
            "The Known kanji page in settings is now Learn.",
        ]),
        new(new Version(0, 9, 2), "New look",
        [
            "A new gold look for the settings, with the pages in a sidebar.",
            "The kanji list (plugin window) matches it.",
        ]),
    ];

    /// <summary>The plugin's version, all four parts (0.9.4.0, or 0.9.4.1 for a hotfix).</summary>
    public static Version Current
    {
        get
        {
            var v = typeof(Plugin).Assembly.GetName().Version ?? new Version(0, 0, 0, 0);
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));
        }
    }

    /// <summary>A version as shown to players: 0.9.4, or 0.9.4.1 for a hotfix.</summary>
    public static string Display(Version v) =>
        v.Revision > 0 ? $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}" : $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";

    /// <summary>The entries newer than <paramref name="lastSeen"/>, up to the running version.</summary>
    public static IEnumerable<ChangelogEntry> Since(Version? lastSeen) =>
        Entries.Where(e => e.Version <= Current && (lastSeen == null || e.Version > lastSeen));
}
