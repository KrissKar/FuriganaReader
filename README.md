<div align="center">

<img src="FuriganaReader/images/icon.png" alt="Furigana Reader icon" width="128" />

# Furigana Reader

**Learn to read Japanese while you play Final Fantasy XIV.**

Furigana Reader is a [Dalamud](https://github.com/goatcorp/Dalamud) plugin that draws furigana (hiragana readings) over the kanji in the game's Japanese interface, shows English meanings when you hover a word, and lets you hide the readings of kanji you already know.

[![Release](https://img.shields.io/github/v/release/KrissKar/FuriganaReader?include_prereleases&label=release)](https://github.com/KrissKar/FuriganaReader/releases)
[![Dalamud API](https://img.shields.io/badge/Dalamud%20API-15-blue)](https://github.com/goatcorp/Dalamud)
[![License: AGPL-3.0](https://img.shields.io/badge/license-AGPL--3.0-green)](LICENSE.md)

<img src="docs/images/quest.png" alt="Furigana over an NPC's dialogue in game" width="800" />

[Features](#features) · [Installation](#installation) · [Usage](#usage) · [FAQ](#faq) · [Credits](#credits)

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

## Installation

Furigana Reader is not in the official plugin list yet. Install it from its own repository:

1. In game, type `/xlsettings` and open the **Experimental** tab.
2. Under **Custom Plugin Repositories**, paste this URL, click **+**, then **Save**:
   ```
   https://raw.githubusercontent.com/KrissKar/FuriganaReader/master/repo.json
   ```
3. Type `/xlplugins`, search for **Furigana Reader** and click **Install**.

> [!NOTE]
> The plugin reads the game's text, so the game language should be set to **Japanese**.

## Usage

| Command | Opens |
| --- | --- |
| `/furigana` | Settings |
| `/furigana kanji` | Kanji List |

In the settings you can turn each feature on or off, change the furigana size, pick the look of the meaning box, open the Kanji List and edit your dictionary.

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
  Core/                Readings (MeCab), dictionaries, meanings, known kanji, text helpers
  Overlay/             Drawing over the game: furigana, tooltips, nameplates, meanings, text capture
  Native/              The Kanji List as a native game window (KamiToolKit)
  Windows/             Settings, Kanji List, dictionary and debug windows
  Data/                Meanings and kanji data (built by the scripts in Tools/)
Tools/                 Scripts that build the data files, and update_repo.py for releases
docs/images/           Screenshots for this page
repo.json              The custom plugin repository
```

### Releasing

1. Raise `<Version>` in `FuriganaReader/FuriganaReader.csproj`.
2. Build in **Release**. DalamudPackager creates `FuriganaReader/bin/x64/Release/FuriganaReader/latest.zip`.
3. Run `python Tools/update_repo.py` to update `repo.json`, and commit.
4. On GitHub, create a release tagged with the version (`0.9.0.0` → `v0.9.0`; the script prints the tag) and attach that `latest.zip` without renaming it.

</details>

## Credits

- **Readings**: [NMeCab](https://github.com/komutan/NMeCab) with the IPA dictionary.
- **Word meanings**: [JMdict](https://www.edrdg.org/wiki/index.php/JMdict-EDICT_Dictionary_Project), the property of the [Electronic Dictionary Research and Development Group](https://www.edrdg.org/), used under the [CC BY-SA 4.0 licence](https://www.edrdg.org/edrdg/licence.html), via [jmdict-simplified](https://github.com/scriptin/jmdict-simplified). Gaps are filled from [English Wiktionary](https://en.wiktionary.org/) (Wiktionary contributors, [CC BY-SA](https://creativecommons.org/licenses/by-sa/4.0/), extracted by [kaikki.org](https://kaikki.org/)). `FuriganaReader/Data/meanings.tsv.gz` is a shortened version (spellings, readings and the first three senses of each entry), shared under the same licence and rebuilt by `Tools/make_meanings.py`.
- **Kanji List**: built by `Tools/make_kanji.py` from [kanji-data](https://github.com/davidluzgouveia/kanji-data) (MIT). Readings and meanings from [KANJIDIC2](https://www.edrdg.org/wiki/index.php/KANJIDIC_Project) (EDRDG, CC BY-SA 4.0), JLPT levels from [Jonathan Waller's JLPT lists](https://www.tanos.co.uk/jlpt/) (CC BY), example sentences from the [Tatoeba Project](https://tatoeba.org/) ([CC BY 2.0 FR](https://creativecommons.org/licenses/by/2.0/fr/)).
- **Native window**: [KamiToolKit](https://github.com/MidoriKami/KamiToolKit) by MidoriKami.

## License

[AGPL-3.0](LICENSE.md)

<sub>FINAL FANTASY XIV © SQUARE ENIX CO., LTD. All rights reserved. Furigana Reader is a fan-made plugin and is not affiliated with or endorsed by Square Enix.</sub>
