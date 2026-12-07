"""
Builds Data/kanji.tsv.gz for the Kanji List window.

Inputs (all downloaded by hand, nothing is fetched at runtime):
  kanji.json  from github.com/davidluzgouveia/kanji-data (MIT). JLPT levels from Jonathan
              Waller's lists, readings and meanings from KANJIDIC2 (EDRDG, CC BY-SA 4.0).
  jmdict-examples-eng-*.json  from github.com/scriptin/jmdict-simplified (JMdict, CC BY-SA 4.0)
              with Tatoeba example sentences (CC BY 2.0 FR).

Usage: python make_kanji.py kanji.json jmdict-examples-eng.json out.tsv.gz

One line per kanji, tab separated:
  kanji, level (5..1), on readings (comma), kun readings (comma), meanings (|), examples
Examples are separated by \x1e; each is japanese \x1f english \x1f word \x1f word reading.
"""
import gzip
import json
import re
import sys

MAX_EXAMPLES = 3
KANJI_RE = re.compile(r'[一-鿿㐀-䶿々]')


def kata_to_hira(s):
    return ''.join(chr(ord(c) - 0x60) if 'ァ' <= c <= 'ヶ' else c for c in s)


VOICED = dict(zip('かきくけこさしすせそたちつてとはひふへほ', 'がぎぐげござじずぜぞだぢづでどばびぶべぼ'))
SEMI = dict(zip('はひふへほ', 'ぱぴぷぺぽ'))


def variants(r):
    """A reading as it can appear inside a word: rendaku and small-tsu forms."""
    out = {r}
    if r and r[0] in VOICED:
        out.add(VOICED[r[0]] + r[1:])
    if r and r[0] in SEMI:
        out.add(SEMI[r[0]] + r[1:])
    if len(r) >= 2 and r[-1] in 'つくちき':
        out.add(r[:-1] + 'っ')
    return out


def main(kanji_path, jmdict_path, out_path):
    kanji = json.load(open(kanji_path, encoding='utf-8'))
    level_of = {k: v['jlpt_new'] for k, v in kanji.items() if v.get('jlpt_new')}

    words = json.load(open(jmdict_path, encoding='utf-8'))['words']

    # Every example sentence by the kanji its word contains.
    by_kanji = {}
    for w in words:
        if not w['kanji'] or not w['kana']:
            continue
        common = any(k['common'] for k in w['kanji'])
        kana = kata_to_hira(w['kana'][0]['text'])
        for form in w['kanji']:
            text = form['text']
            chars = [c for c in text if c in level_of]
            if not chars:
                continue
            for sense in w['sense']:
                for ex in sense.get('examples') or []:
                    jp = next((s['text'] for s in ex['sentences'] if s['lang'] == 'jpn'), None)
                    en = next((s['text'] for s in ex['sentences'] if s['lang'] == 'eng'), None)
                    if not jp or not en or not stands_alone(text, jp):
                        continue
                    for c in set(chars):
                        by_kanji.setdefault(c, []).append((w, text, kana, common, jp, en))
            break  # the first kanji form is enough

    lines = []
    for k, v in kanji.items():
        level = v.get('jlpt_new')
        if not level:
            continue

        on = [kata_to_hira(r) for r in v.get('readings_on') or []]
        kun = [r for r in v.get('readings_kun') or []]
        meanings = [m for m in v.get('meanings') or [] if 'Radical (no.' not in m]

        readings = [(r, 'on') for r in on] + [(r.replace('-', '').split('.')[0], 'kun') for r in kun]
        readings = [(r, t) for r, t in readings if r]

        best = {}  # reading -> (score, example)
        for (w, text, kana, common, jp, en) in by_kanji.get(k, []):
            used = reading_used(k, text, kana, readings)
            if used is None:
                continue
            score = 0.0
            score += 0 if common else 40
            score += 4 * max(0, len(KANJI_RE.findall(text)) - 1)
            # Other kanji in the word should not be harder than this one.
            for c in KANJI_RE.findall(text):
                lv = level_of.get(c)
                if c != k and (lv is None or lv < level):
                    score += 10
            length = len(jp)
            score += abs(length - 14) * 0.6
            # Kanji in the sentence that are harder than this one make it a worse example.
            for c in KANJI_RE.findall(jp):
                lv = level_of.get(c)
                if lv is None:
                    score += 12
                elif lv < level:
                    score += 6 * (level - lv)
            entry = (score, jp, en, text, kana)
            if used not in best or score < best[used][0]:
                best[used] = entry

        # Most common reading first (the order KANJIDIC lists them), one sentence per reading.
        order = []
        for r, _ in readings:
            if r in best and r not in order:
                order.append(r)
        picked = [best[r] for r in order][:MAX_EXAMPLES]
        examples = '\x1e'.join('\x1f'.join(e[1:]) for e in picked)

        lines.append((level, v.get('freq') or 99999, v.get('strokes') or 99, k, '\t'.join([
            k, str(level), ','.join(on), ','.join(kun), '|'.join(meanings), examples])))

    lines.sort(key=lambda x: (-x[0], x[1], x[2]))
    with gzip.open(out_path, 'wt', encoding='utf-8', newline='\n') as f:
        for line in lines:
            f.write(line[4] + '\n')

    missing = sum(1 for l in lines if l[4].endswith('\t'))
    print(f'{len(lines)} kanji written, {missing} without an example sentence')


def stands_alone(text, jp):
    """The word appears in the sentence and is not just part of a longer kanji compound."""
    start = 0
    while True:
        i = jp.find(text, start)
        if i < 0:
            return False
        before = jp[i - 1] if i > 0 else ''
        after = jp[i + len(text)] if i + len(text) < len(jp) else ''
        if not (before and KANJI_RE.match(before)) and not (after and KANJI_RE.match(after) and KANJI_RE.match(text[-1])):
            return True
        start = i + 1


def reading_used(k, text, kana, readings):
    """Which reading of kanji k the word text (read as kana) uses, or None."""
    # Drop okurigana at the end of the word from both forms.
    tail = ''
    while text and not KANJI_RE.match(text[-1]):
        tail = text[-1] + tail
        text = text[:-1]
    tail = kata_to_hira(tail)
    if tail:
        if not kana.endswith(tail):
            return None
        kana = kana[:-len(tail)]

    if text == k:
        for r, _ in readings:
            if kana == r:
                return r
        return None

    first = text[0] == k
    last = text[-1] == k
    best = None
    for r, _ in readings:
        for var in variants(r):
            ok = (kana.startswith(var) if first else kana.endswith(var) if last else var in kana[1:-1])
            if ok and (best is None or len(r) > len(best)):
                best = r
    return best


if __name__ == '__main__':
    main(*sys.argv[1:4])
