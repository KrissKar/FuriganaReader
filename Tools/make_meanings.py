"""Builds FuriganaReader/Data/meanings.tsv.gz, the plugin's word meanings, from up to three sources.

Usage:
  python make_meanings.py JMDICT_JSON OUT [--older OLD_MEANINGS] [--wiktionary KAIKKI_JSONL]

  JMDICT_JSON   jmdict-eng from https://github.com/scriptin/jmdict-simplified/releases (unzipped .json)
  OUT           the file to write, e.g. FuriganaReader/Data/meanings.tsv.gz
  --older       an older meanings file: its entries whose spellings the new JMdict no longer has are
                kept (JMdict sometimes drops words games still use, such as 飛空艇)
  --wiktionary  "All entries in JSONL format" from https://kaikki.org/dictionary/Japanese/
                (English Wiktionary): words neither JMdict has are added

Each layer only fills gaps: a spelling a higher layer has is never taken from a lower one.

JMdict is the property of the Electronic Dictionary Research and Development Group; Wiktionary
content is by its contributors. Both are used under the Creative Commons Attribution-ShareAlike licence.

Output: one line per entry that has a kanji spelling:
kanji forms (|) <tab> kana forms (|) <tab> common 1/0 <tab> senses (first 3, up to 4 glosses each,
"; " between glosses, "|" between senses) <tab> source (J = JMdict, W = Wiktionary).
"""
import argparse
import gzip
import json
import re

MAX_SENSES = 3
MAX_GLOSSES = 4

# Wiktionary pages that only point at another word (conjugated forms, old spellings).
FORM_OF = re.compile(r'\b(forms? of|tense|perfective|imperative|conjunctive|stem of|alternative spelling|'
                     r'kyūjitai|obsolete spelling|misspelling)\b', re.IGNORECASE)
SKIP_POS = {'name', 'character', 'soft-redirect', 'romanization', 'symbol'}


def is_kanji(c):
    return '一' <= c <= '鿿' or '㐀' <= c <= '䶿' or c in '々〆'


def is_kana(s):
    return all('ぁ' <= c <= 'ヿ' or c == 'ー' for c in s)


def clean(text):
    return text.replace('|', '/').replace('\t', ' ').replace('\n', ' ').strip()


def jmdict_lines(path):
    with open(path, encoding='utf-8') as f:
        data = json.load(f)

    for word in data['words']:
        kanji = [k['text'] for k in word.get('kanji', [])]
        if not kanji:
            continue  # kana-only words are never under a kanji reading
        kana = [k['text'] for k in word.get('kana', [])]
        common = any(k.get('common') for k in word.get('kanji', []) + word.get('kana', []))

        senses = []
        for sense in word.get('sense', []):
            glosses = [g['text'] for g in sense.get('gloss', []) if g.get('lang', 'eng') == 'eng']
            if glosses:
                senses.append(clean('; '.join(glosses[:MAX_GLOSSES])))
            if len(senses) == MAX_SENSES:
                break

        if senses:
            yield kanji, kana, common, senses

    print(f"JMdict {data.get('dictDate')} (jmdict-simplified {data.get('version')})")


def wiktionary_entries(path):
    words = {}
    for line in open(path, encoding='utf-8'):
        entry = json.loads(line)
        word = entry.get('word', '')
        if len(word) < 2 or not any(is_kanji(c) for c in word) or entry.get('pos') in SKIP_POS:
            continue

        senses = []
        for sense in entry.get('senses', []):
            tags = sense.get('tags', [])
            if 'form-of' in tags or 'alt-of' in tags:
                continue
            glosses = [g for g in sense.get('glosses', []) if not FORM_OF.search(g)]
            if glosses:
                senses.append(clean('; '.join(glosses[:MAX_GLOSSES])))
        if not senses:
            continue

        kana = [f['form'] for f in entry.get('forms', []) if is_kana(f.get('form', ''))]
        item = words.setdefault(word, ([], []))
        item[0].extend(k for k in kana if k not in item[0])
        item[1].extend(s for s in senses if s not in item[1])

    for word, (kana, senses) in words.items():
        yield [word], kana[:3], False, senses[:MAX_SENSES]


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('jmdict')
    parser.add_argument('out')
    parser.add_argument('--older')
    parser.add_argument('--wiktionary')
    args = parser.parse_args()

    spellings = set()
    counts = {'JMdict': 0, 'older JMdict': 0, 'Wiktionary': 0}

    with gzip.open(args.out, 'wt', encoding='utf-8', compresslevel=9, newline='\n') as f:
        f.write('# Word meanings for Furigana Reader. JMdict (EDRDG) and English Wiktionary, CC BY-SA. '
                'Columns: kanji forms | kana forms | common | senses | source\n')

        def write(kanji, kana, common, senses, source):
            f.write('\t'.join(['|'.join(kanji), '|'.join(kana), '1' if common else '0', '|'.join(senses), source]) + '\n')

        for kanji, kana, common, senses in jmdict_lines(args.jmdict):
            write(kanji, kana, common, senses, 'J')
            spellings.update(kanji)
            counts['JMdict'] += 1

        if args.older:
            for line in gzip.open(args.older, 'rt', encoding='utf-8'):
                if line.startswith('#') or '\t' not in line:
                    continue
                cols = line.rstrip('\n').split('\t')
                if len(cols) < 4 or any(form in spellings for form in cols[0].split('|')):
                    continue
                write(cols[0].split('|'), cols[1].split('|') if cols[1] else [], cols[2] == '1',
                      cols[3].split('|'), cols[4] if len(cols) > 4 else 'J')
                spellings.update(cols[0].split('|'))
                counts['older JMdict'] += 1

        if args.wiktionary:
            for kanji, kana, common, senses in wiktionary_entries(args.wiktionary):
                if kanji[0] in spellings:
                    continue
                write(kanji, kana, common, senses, 'W')
                spellings.update(kanji)
                counts['Wiktionary'] += 1

    print(', '.join(f'{v} from {k}' for k, v in counts.items()), f'written to {args.out}')


if __name__ == '__main__':
    main()
