# Furigana Reader

A Dalamud plugin for Final Fantasy XIV that draws furigana (hiragana readings) above the kanji in the game's Japanese UI, to help with learning to read Japanese while playing.

## Features

- Furigana drawn directly over the game's own text, matched to its position, size and colour.
- Furigana Tooltips: action and item tooltips get extra line spacing so the readings fit.
- Hover popup with the readings of the text under the mouse (Debug Menu).
- Word meanings: hover a kanji word to see its English meanings in a game-styled box.
- My Dictionary: add your own readings for words the dictionary reads wrong.

Readings come from MeCab with the IPA dictionary (LibNMeCab).

## Use

Type `/furigana` in game to open the settings. The Debug Menu and My Dictionary open from there.

## Project layout

```
FuriganaReader/
  Plugin.cs            Entry point: services, windows, the /furigana command
  Configuration.cs     Saved settings
  Core/                Readings: MeCab, the user dictionary, text helpers
  Overlay/             Drawing over the game: furigana, tooltips, hover popup, text capture
  Windows/             Settings, Debug Menu and My Dictionary windows
```

## Building

Open `FuriganaReader.slnx` in Visual Studio (needs the .NET 10 SDK and XIVLauncher with Dalamud installed) and build. Add the built `FuriganaReader/bin/x64/Debug/FuriganaReader.dll` to Dalamud's dev plugin locations (`/xlsettings` > Experimental).

## Credits

Word meanings come from [JMdict](https://www.edrdg.org/wiki/index.php/JMdict-EDICT_Dictionary_Project), the property of the [Electronic Dictionary Research and Development Group](https://www.edrdg.org/), used under the [Creative Commons Attribution-ShareAlike 4.0 licence](https://www.edrdg.org/edrdg/licence.html), with gaps filled from [English Wiktionary](https://en.wiktionary.org/) (content by Wiktionary contributors, [CC BY-SA](https://creativecommons.org/licenses/by-sa/4.0/), extracted by [kaikki.org](https://kaikki.org/)).

`FuriganaReader/Data/meanings.tsv.gz` is a shortened version (kanji spellings, readings and the first three senses of each entry), shared under the same licence. It is made from, in order of priority: the 30 November 2026 JMdict via [jmdict-simplified](https://github.com/scriptin/jmdict-simplified); about 950 entries from the April 2021 JMdict that newer releases no longer have (such as 飛空艇); and about 5,000 words from Wiktionary that neither JMdict has. `Tools/make_meanings.py` rebuilds it from newer downloads.

The Kanji List uses `FuriganaReader/Data/kanji.tsv.gz`, built by `Tools/make_kanji.py` from [kanji-data](https://github.com/davidluzgouveia/kanji-data) (MIT). Its readings and meanings come from [KANJIDIC2](https://www.edrdg.org/wiki/index.php/KANJIDIC_Project) (EDRDG, [CC BY-SA 4.0](https://www.edrdg.org/edrdg/licence.html)) and its JLPT levels from [Jonathan Waller's JLPT lists](https://www.tanos.co.uk/jlpt/) (CC BY). Example sentences are from the [Tatoeba Project](https://tatoeba.org/) ([CC BY 2.0 FR](https://creativecommons.org/licenses/by/2.0/fr/)), as linked to JMdict words by [jmdict-simplified](https://github.com/scriptin/jmdict-simplified).
