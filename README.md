# Furigana Reader

A Dalamud plugin for Final Fantasy XIV that draws furigana (hiragana readings) above the kanji in the game's Japanese UI, to help with learning to read Japanese while playing.

## Features

- Furigana drawn directly over the game's own text, matched to its position, size and colour.
- Furigana Tooltips: action and item tooltips get extra line spacing so the readings fit.
- Hover popup with the readings of the text under the mouse (Debug Menu).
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
