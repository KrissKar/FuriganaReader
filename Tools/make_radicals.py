"""Builds Data/radicals.tsv.br and Data/JapaneseRadicals.otf for the Radicals window.

  python make_radicals.py KANJIALIVE OUT_DIR

  KANJIALIVE  a copy of https://github.com/kanjialive/kanji-data-media (CC BY 4.0, Kanji alive):
              language-data/japanese-radicals.csv (the 214 radicals and their 107 variants),
              language-data/ka_data.csv (1,235 kanji with their radical, used for the examples)
              and radicals-font/JapaneseRadicals-Regular.otf (Apache 2.0, derived from Source
              Han Sans by Adobe), which draws the variants Unicode has no character for.
  OUT_DIR     FuriganaReader/Data

The notes on each radical (the words it creates, what it first depicted) are in radical_notes.tsv
next to this script.

Output lines:
  R <tab> number <tab> shown <tab> plain <tab> strokes <tab> meaning <tab> reading <tab> romaji
    <tab> position <tab> important (1 or empty) <tab> number of the radical it is a variant of
      one per entry, in Kanji alive order; shown is the character to draw (in the radicals font
      for the private-use ones), plain is the radical as an ordinary kanji, for searching
  N <tab> number <tab> category <tab> depicted                   the notes of a radical
  E <tab> number <tab> kanji <tab> reading <tab> meaning         an example kanji with the radical

Needs: pip install brotli fonttools
"""
import csv
import os
import shutil
import sys
import unicodedata

from datafile import write_text

# ImGui fonts only hold characters up to U+FFFF: these two radicals get private-use codes in the
# shipped copy of the font, which is drawn instead.
REMAPPED = {'𠆢': '\ue7f0', '𦉰': '\ue7f1'}
EXAMPLES = 4


def first_reading(readings):
    """The first reading that is a whole word (はなす, not the stem はな of はな.す)."""
    parts = [r.strip() for r in readings.replace('、', ',').split(',') if r.strip()]
    for r in parts:
        if not any(o != r and o.startswith(r) for o in parts):
            return r
    return parts[0] if parts else ''


def main(kanjialive, out_dir):
    here = os.path.dirname(os.path.abspath(__file__))
    rows = list(csv.DictReader(open(os.path.join(kanjialive, 'language-data', 'japanese-radicals.csv'), encoding='utf-8')))
    kanji = list(csv.DictReader(open(os.path.join(kanjialive, 'language-data', 'ka_data.csv'), encoding='utf-8')))

    notes = {}
    for line in open(os.path.join(here, 'radical_notes.tsv'), encoding='utf-8'):
        if line.startswith('#') or not line.strip():
            continue
        number, _, category, depicted = line.rstrip('\n').split('\t')
        notes[int(number)] = (category, depicted)

    # Numbers: each entry by its place in the table; each base radical also by its Kangxi number.
    number_of, kangxi_number, kangxi = {}, {}, 0
    for i, row in enumerate(rows, 1):
        number_of[row['Radical']] = i
        if row['Origin'] == 'Kangxi':
            kangxi += 1
            kangxi_number[i] = kangxi
    if kangxi != 214 or len(notes) != 214:
        raise SystemExit(f'expected 214 radicals and notes, found {kangxi} and {len(notes)}')

    # Examples: kanji filed under each entry, easiest first (school grade, then strokes).
    filed = {}
    for k in kanji:
        if k['radical'] in number_of:
            filed.setdefault(number_of[k['radical']], []).append(k)
    for ks in filed.values():
        ks.sort(key=lambda k: (int(k['kgrade']) if k['kgrade'].isdigit() else 99, int(k['kstroke'])))

    with write_text(os.path.join(out_dir, 'radicals.tsv.br')) as out:
        out.write('# Radicals: Kanji alive (CC BY 4.0), notes in Tools/radical_notes.tsv. Built by Tools/make_radicals.py.\n')
        base_of = {}
        for i, row in enumerate(rows, 1):
            radical = row['Radical']
            base = number_of.get(row['Variant-of'], '') if row['Variant-of'] else ''
            base_of[i] = base or i
            shown = REMAPPED.get(radical, radical)
            plain = unicodedata.normalize('NFKC', radical)
            position = row['Position-R'].split(',')[-1].strip()
            out.write('\t'.join(['R', str(i), shown, plain, row['Stroke#'], row['Meaning'], row['Reading'],
                                 row['Reading-R'], position, '1' if row['Importance'] else '', str(base)]) + '\n')
            if i in kangxi_number:
                category, depicted = notes[kangxi_number[i]]
                out.write(f'N\t{i}\t{category}\t{depicted}\n')

        # A radical shows kanji filed under it, then under its variants (水: 水 泉, then 海 池...);
        # a variant shows its own.
        for i in range(1, len(rows) + 1):
            pool = list(filed.get(i, []))
            if base_of[i] == i:
                for j in range(1, len(rows) + 1):
                    if j != i and base_of[j] == i:
                        pool += filed.get(j, [])
            for k in pool[:EXAMPLES]:
                kun = first_reading(k['kunyomi_ja'])
                on = first_reading(k['onyomi_ja'])
                reading = f'{kun} · {on}' if kun and on else kun or on
                meaning = ', '.join(m.strip() for m in k['kmeaning'].split(',')[:2])
                out.write(f'E\t{i}\t{k["kanji"]}\t{reading}\t{meaning}\n')

    write_font(kanjialive, out_dir)
    print(f'{len(rows)} radicals, examples for {sum(1 for i in range(1, len(rows) + 1) if filed.get(i))} directly')


def write_font(kanjialive, out_dir):
    """The radicals font, with the two radicals above U+FFFF also at private-use codes."""
    from fontTools.ttLib import TTFont
    font = TTFont(os.path.join(kanjialive, 'radicals-font', 'JapaneseRadicals-Regular.otf'))
    for table in font['cmap'].tables:
        if table.isUnicode():
            for radical, code in REMAPPED.items():
                glyph = font.getBestCmap().get(ord(radical))
                if glyph:
                    table.cmap[ord(code)] = glyph
    font.save(os.path.join(out_dir, 'JapaneseRadicals.otf'))
    shutil.copyfile(os.path.join(kanjialive, 'radicals-font', 'LICENSE.txt'), os.path.join(out_dir, 'JapaneseRadicals-LICENSE.txt'))


if __name__ == '__main__':
    if len(sys.argv) != 3:
        print(__doc__)
    else:
        main(*sys.argv[1:])
