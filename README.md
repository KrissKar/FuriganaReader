<div align="center">

<img src="FuriganaReader/images/icon.png" alt="Furigana Reader icon" width="128" />

# Furigana Reader

**Learn to read Japanese while you play Final Fantasy XIV.**

Furigana Reader is a [Dalamud](https://github.com/goatcorp/Dalamud) plugin that draws furigana (hiragana readings) over the kanji in the game's Japanese interface, shows English meanings when you hover a word, and lets you hide the readings of kanji you already know. Its Learn section teaches the pieces of the language: kana, vocabulary, particles, radicals and kanji.

[![Version](https://img.shields.io/badge/dynamic/json?url=https%3A%2F%2Fraw.githubusercontent.com%2FKrissKar%2FPhoenixWorks%2Fmain%2Frepo.json&query=%24%5B%3F(%40.InternalName%3D%3D%27FuriganaReader%27)%5D.AssemblyVersion&label=version)](https://github.com/KrissKar/PhoenixWorks)
[![Dalamud API](https://img.shields.io/badge/Dalamud%20API-15-blue)](https://github.com/goatcorp/Dalamud)
[![License: AGPL-3.0](https://img.shields.io/badge/license-AGPL--3.0-green)](LICENSE.md)

<img src="docs/images/quest.png" alt="Furigana over an NPC's dialogue in game" width="800" />

[Features](#features) · [Learn](#learn) · [Installation](#installation) · [Usage](#usage) · [FAQ](#faq) · [Credits](#credits)

</div>

---

## Features

### Furigana on the game's own text

Readings are drawn directly over the kanji, matched to the text's position, size and colour, so they look like part of the game. They follow windows as you move, scale and scroll them.

Works in windows, lists, quest and dialogue text, tooltips, cast bars, target bars and nameplates.

<div align="center">
<img src="docs/images/overview.png" alt="Furigana over a duty's description" height="560" />
<img src="docs/images/tooltip.png" alt="Furigana in an item tooltip" height="560" />
</div>

### Word meanings on hover

Hover any word to see its English meanings in a box drawn like the game's own. Compound words are looked up as a whole, so 陸戦隊 shows "marines" rather than three separate pieces.

<div align="center">
<img src="docs/images/meaning.png" alt="Meaning box over a hovered word" width="439" />
</div>

### Kanji List

All 2,211 JLPT kanji from N5 to N1, each with its readings, meanings and example sentences (with furigana). Mark the kanji you know: words made only of learned kanji lose their furigana everywhere in the game, so the help fades as you learn.

Each kanji also shows the parts it is drawn from and what they mean, like 休: a person 亻 next to a tree 木. To find a kanji you can't read, click the **部 Radicals** button left of the search: a panel opens on the left of the window with every part, by stroke count. Pick the parts you see; the list narrows to the kanji that have them all.

The **Study Guideline** button right of the search explains what kanji are made of: radicals and components, the four kinds of kanji, why most are phono-semantic (one part for the meaning, one for the sound), and step by step how to find a kanji's meaning and guess its reading.

Choose between a plugin window or a native game window that follows the game's theme and has its usual scale menu.

<div align="center">
<img src="docs/images/kanji-list.png" alt="The Kanji List as a native game window" width="860" />
</div>

### Nameplate furigana

Character and NPC names over their heads get readings too.

<div align="center">
<img src="docs/images/nameplates.png" alt="Furigana over an NPC's nameplate" width="360" />
</div>

### My Dictionary

The dictionary sometimes reads names and FFXIV terms wrong. Add your own reading (and, if you like, a meaning) for any word or phrase, and it is used everywhere. The plugin also ships a small glossary of FFXIV terms, which you can look through with *View shipped dictionary*.

<div align="center">
<img src="docs/images/dictionary.png" alt="My Dictionary window" width="700" />
</div>

---

## Learn

The Learn page in the settings breaks Japanese into pieces you can study one at a time, then put together to read a sentence on your own.

### Kana

Hiragana and katakana charts laid out the Japanese way, read top to bottom and right to left: the basic sounds (gojūon), the voiced ones (dakuten) and the combined ones (yōon). Click a kana to see it large, how it is read, how to tell it apart from look-alikes and an example word. Switch between the two scripts on the same kana to compare them, and hide the romaji to test yourself.

### Vocabulary

The JLPT vocabulary from N5 to N1, about 8,000 words, written in kana first so you can learn words before their kanji. Each word shows its romaji, its kanji spelling, what kind of word it is and its main meaning, with a little context where two words would otherwise look the same: 赤 "red (the colour)" and 赤い "red (describing a thing)", わたし and ぼく, ひとつ "one (counting things)". Search in kana, romaji or English, filter by type, and sort in kana order or by level.

Right-click a word to mark it as learned: each level shows how many of its words you know, a switch hides the learned ones, and Ctrl-click marks a whole level. Click a kanji in a word's spelling to open it in the Kanji List.

### Particles

The 15 most common particles (は, が, を, に, で and more), each with a plain explanation and example sentences set in the game (ポーションを飲みます, エオルゼアへようこそ). The first particles also have a drawing of what they do, with more on the way. Every example is broken into its pieces, the particle picked out in gold, so you can see how the sentence is built.

### Radicals

All 321 radicals from Kanji alive: the 214 classical radicals and their variants, laid out like the Kanji List. Pick a stroke count on the left, or search by the radical, its reading or its meaning. Click one to see its reading and meaning, its variants and where each sits in a kanji (氵 さんずい on the left, 宀 うかんむり on top), the kind of words it creates, what it first depicted, and common kanji that use it.

The **Study Guideline** button next to the search explains how radicals work: the clues they give to a kanji's meaning, the seven places they sit in a kanji (へん, つくり, かんむり, あし, たれ, にょう, かまえ), and why to start with the radicals marked with a gold **!**, the most common ones.

### What's new

After an update, a short window shows what changed. Open it again from the version under the plugin's name in the settings.

---

## Installation

Furigana Reader is not in the official plugin list yet. Install it from [PhoenixWorks](https://github.com/KrissKar/PhoenixWorks), the repository for all my plugins:

1. In game, type `/xlsettings` and open the **Experimental** tab.
2. Under **Custom Plugin Repositories**, paste this URL, click **+**, then **Save**:
   ```
   https://raw.githubusercontent.com/KrissKar/PhoenixWorks/main/repo.json
   ```
3. Type `/xlplugins`, search for **Furigana Reader** and click **Install**.

> [!TIP]
> Already using the old `KrissKar/FuriganaReader` repository URL? Replace it with the one above to keep getting updates.

> [!NOTE]
> The plugin reads the game's text, so the game language should be set to **Japanese**.

## Usage

| Command | Opens |
| --- | --- |
| `/furigana` | Settings |
| `/furigana kana` | Kana charts |
| `/furigana vocabulary` | Vocabulary |
| `/furigana particles` | Particles |
| `/furigana radicals` | Radicals |
| `/furigana kanji` | Kanji List |
| `/furigana news` | What's new |

In the settings you can turn each feature on or off, change the furigana size, pick the look of the meaning box, open the Learn windows and the Kanji List, and edit your dictionary.

## FAQ

<details>
<summary><b>A word has the wrong reading.</b></summary>

Readings come from a general Japanese dictionary, which does not know every name or FFXIV term, and Japanese words can have several readings. Add the right one in **My Dictionary** (Settings → *Edit my dictionary*). An entry can include the words around it, so it only applies in that context.
</details>

<details>
<summary><b>Some window has no furigana.</b></summary>

A few HUD parts are skipped on purpose because they change every frame (action bars, the chat log, the party list). If a normal window is missing furigana, please open an issue with a screenshot.
</details>

<details>
<summary><b>Does it slow the game down?</b></summary>

Readings are worked out in the background and remembered, so drawing them costs very little each frame.
</details>

<details>
<summary><b>Does it work with other plugins?</b></summary>

Yes. It only draws over the game and adds spacing to tooltips, and it is tested together with plugins that change tooltips (such as PriceInsight).
</details>

## Feedback

Found a bug or have an idea? [Open an issue](https://github.com/KrissKar/FuriganaReader/issues).

---

<details>
<summary><b>For developers</b></summary>

### Building

Open `FuriganaReader.slnx` in Visual Studio (needs the .NET 10 SDK and XIVLauncher with Dalamud installed) and build. Add the built `FuriganaReader/bin/x64/Debug/FuriganaReader.dll` to Dalamud's dev plugin locations (`/xlsettings` → Experimental). `/furigana debug` opens the Debug Menu (frame cost, layout boxes, window dumps).

### Project layout

```
FuriganaReader/
  Plugin.cs            Entry point: services, windows, the /furigana command
  Configuration.cs     Saved settings
  Core/                Readings (MeCab), dictionaries, meanings, known kanji, kana, particles,
                       vocabulary, the changelog, text helpers
  Overlay/             Drawing over the game: furigana, tooltips, nameplates, meanings, text capture
  Native/              The Kanji List as a native game window (KamiToolKit)
  Windows/             Settings, Learn (kana, particles, radicals), Vocabulary, Kanji List and its radicals panel, Study Guidelines, What's new,
                       dictionary and debug windows
  Data/                Meanings, kanji and vocabulary data and the MeCab dictionary, Brotli-compressed
                       (built by the scripts in Tools/, which need: pip install brotli)
  Pictures/particles/  The particle drawings, one per particle (<romaji>.png)
Tools/                 Scripts that build the data files
docs/images/           Screenshots for this page
```

### Releasing

Releases are published through [PhoenixWorks](https://github.com/KrissKar/PhoenixWorks), whose GitHub Action updates its `repo.json`.

1. Raise `<Version>` in `FuriganaReader/FuriganaReader.csproj`, and add an entry for it at the top of `Core/Changelog.cs`.
2. Build in **Release**. DalamudPackager creates `FuriganaReader/bin/x64/Release/FuriganaReader/latest.zip`.
3. Commit and push.
4. In PhoenixWorks, create a release tagged `FuriganaReader-v<version>` (`0.9.6.0` → `FuriganaReader-v0.9.6`) and attach that `latest.zip`. Leave "pre-release" unticked, or only testing users get it.

</details>

## Credits

- **Readings**: [NMeCab](https://github.com/komutan/NMeCab) with the IPA dictionary, shipped compressed in `FuriganaReader/Data/IpaDic` (its licence is in `COPYING` there) and repacked by `Tools/pack_data.py`.
- **Word meanings**: [JMdict](https://www.edrdg.org/wiki/index.php/JMdict-EDICT_Dictionary_Project), the property of the [Electronic Dictionary Research and Development Group](https://www.edrdg.org/), used under the [CC BY-SA 4.0 licence](https://www.edrdg.org/edrdg/licence.html), via [jmdict-simplified](https://github.com/scriptin/jmdict-simplified). Gaps are filled from [English Wiktionary](https://en.wiktionary.org/) (Wiktionary contributors, [CC BY-SA](https://creativecommons.org/licenses/by-sa/4.0/), extracted by [kaikki.org](https://kaikki.org/)). `FuriganaReader/Data/meanings.tsv.br` is a shortened version (spellings, readings and the first three senses of each entry), shared under the same licence and rebuilt by `Tools/make_meanings.py`.
- **Vocabulary**: built by `Tools/make_words.py`. The words and their levels are [Jonathan Waller's JLPT lists](https://www.tanos.co.uk/jlpt/) ([CC BY](https://creativecommons.org/licenses/by/4.0/)), as kept by [open-anki-jlpt-decks](https://github.com/jamsinclair/open-anki-jlpt-decks) (MIT). Meanings from [JMdict](https://www.edrdg.org/wiki/index.php/JMdict-EDICT_Dictionary_Project) (EDRDG, CC BY-SA 4.0), shortened to each word's main meaning with some edits; `FuriganaReader/Data/words.tsv.br` is shared under the same licence.
- **Particle drawings**: by KrissKar.
- **Radicals**: built by `Tools/make_radicals.py` from [Kanji alive](https://github.com/kanjialive/kanji-data-media) ([CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)): the radicals, their readings, meanings, positions and variants, and the example kanji. The notes on what each radical creates and depicted are written for the plugin (`Tools/radical_notes.tsv`). The variants with no Unicode character are drawn with Kanji alive's *Japanese Radicals* font ([Apache 2.0](http://www.apache.org/licenses/LICENSE-2.0), derived from Source Han Sans by Adobe), shipped as `FuriganaReader/Data/JapaneseRadicals.otf` with two radicals also mapped to private-use codes.
- **Kanji parts**: built by `Tools/make_parts.py` from [KRADFILE/RADKFILE](https://www.edrdg.org/krad/kradinf.html) (EDRDG, [CC BY-SA](https://www.edrdg.org/edrdg/licence.html)) as converted to UTF-8 by [kradical](https://github.com/tim-harding/kradical); the part meanings are written for the plugin. `FuriganaReader/Data/parts.tsv.br` is shared under the same licence.
- **Kanji List**: built by `Tools/make_kanji.py` from [kanji-data](https://github.com/davidluzgouveia/kanji-data) (MIT). Readings and meanings from [KANJIDIC2](https://www.edrdg.org/wiki/index.php/KANJIDIC_Project) (EDRDG, CC BY-SA 4.0), JLPT levels from [Jonathan Waller's JLPT lists](https://www.tanos.co.uk/jlpt/) (CC BY), example sentences from the [Tatoeba Project](https://tatoeba.org/) ([CC BY 2.0 FR](https://creativecommons.org/licenses/by/2.0/fr/)).
- **Native window**: [KamiToolKit](https://github.com/MidoriKami/KamiToolKit) by MidoriKami.

## License

[AGPL-3.0](LICENSE.md)

<sub>FINAL FANTASY XIV © SQUARE ENIX CO., LTD. All rights reserved. Furigana Reader is a fan-made plugin and is not affiliated with or endorsed by Square Enix.</sub>
