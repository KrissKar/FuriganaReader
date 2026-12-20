"""Builds FuriganaReader/Data/words.tsv.gz, the Learn window's word list: the JLPT vocabulary
(N5 to N1), each word with its kana, its usual kanji spelling, whether it is usually written in
kana, its part of speech and its meanings.

Usage:
  python make_words.py JMDICT_JSON JLPT_DIR OUT

  JMDICT_JSON  jmdict-eng from https://github.com/scriptin/jmdict-simplified/releases (unzipped .json)
  JLPT_DIR     a folder with n5.csv ... n1.csv from
               https://github.com/jamsinclair/open-anki-jlpt-decks/tree/main/src
  OUT          the file to write, e.g. FuriganaReader/Data/words.tsv.gz

Sources: JMdict is the property of the Electronic Dictionary Research and Development Group, used
under the Creative Commons Attribution-ShareAlike licence. The JLPT lists are Jonathan Waller's
(tanos.co.uk, CC BY), as kept by the open-anki-jlpt-decks project (MIT).

Output, one line per word, easiest level first (a word in two lists keeps the easier level):
level <tab> kana <tab> kanji spelling (empty: none) <tab> usually kana 1/0 <tab> part of speech
<tab> senses (first 3, up to 4 glosses each, "; " between glosses, "|" between senses)
"""
import csv
import gzip
import json
import re
import sys
from collections import defaultdict

MAX_SENSES = 3
MAX_GLOSSES = 4

POS = [  # JMdict part-of-speech tag prefix -> short name, first match wins
    ('adj-i', 'i-adjective'), ('adj-ix', 'i-adjective'), ('adj-na', 'na-adjective'),
    ('adj-no', 'noun'), ('adj-pn', 'pre-noun'), ('adj', 'adjective'),
    ('adv', 'adverb'), ('aux-v', 'auxiliary verb'), ('aux', 'auxiliary'),
    ('conj', 'conjunction'), ('cop', 'copula'), ('ctr', 'counter'), ('exp', 'expression'),
    ('int', 'interjection'), ('num', 'number'), ('pn', 'pronoun'), ('pref', 'prefix'),
    ('prt', 'particle'), ('suf', 'suffix'), ('vs', 'suru verb'), ('v', 'verb'), ('n', 'noun'),
]
BAD_FORM = {'sK', 'iK', 'oK', 'rK', 'ik', 'ok', 'sk'}  # search-only, irregular, old, rare forms
SKIP_SENSE = {'vulg', 'X', 'derog', 'euph', 'sens'}    # crude, euphemistic or sensitive senses: not for a learning list


def has_kanji(s):
    return any('一' <= c <= '鿿' or '㐀' <= c <= '䶿' or c == '々' for c in s)


def clean(s):
    """The plain word from a list entry: no ~, no (notes), the first of several variants."""
    s = re.sub(r'[（(][^)）]*[)）]', '', s)
    s = s.replace('～', '').replace('〜', '').replace('~', '').strip()
    return re.split(r'[・、,/／;；\s]+', s)[0] if s else s


# The few words whose JLPT list entry leads with a side meaning: their main English word, set by hand.
OVERRIDES = {
    ('あつい', '厚い'): 'thick', ('くち', '口'): 'mouth', ('みなさん', '皆さん'): 'everyone',
    ('すっかり', ''): 'completely', ('こちら', ''): 'this way', ('こっち', ''): 'this way',
    ('そちら', ''): 'that way', ('そっち', ''): 'that way',
    ('あまい', '甘い'): 'sweet', ('かぎ', '鍵'): 'key', ('とり', '鳥'): 'bird', ('はる', '貼る'): 'to stick (on)',
    ('ひくい', '低い'): 'low', ('コート', ''): 'coat', ('だいがく', '大学'): 'university',
    ('ほしい', '欲しい'): 'want (something)', ('まえ', '前'): 'in front (of)',
    ('あつい', '暑い'): 'hot (weather)',
    # N4 to N1
    ('なくなる', '亡くなる'): 'to die (to pass away)', ('さしあげる', '差し上げる'): 'to give (humble)',
    ('よると', ''): 'according to', ('かたい', '堅'): 'hard (solid)', ('つづく', '続く'): 'to continue',
    ('まいる', '参る'): 'to go, to come (humble)', ('おかげ', 'お陰'): 'thanks to', ('せい', '所為'): 'fault (because of)',
    ('うれる', '売れる'): 'to be sold', ('もっとも', '尤も'): 'quite right (natural)', ('ただ', '唯'): 'only (just)',
    ('としより', '年寄'): 'old person', ('つける', '着ける'): 'to put on (to wear)', ('とめる', '泊める'): 'to let (someone) stay',
    ('はかせ', '博士'): 'PhD (doctor)', ('ばったり', ''): '(meeting) by chance', ('ふり', '振り'): 'pretending (to)',
    ('しゅ', '手'): 'person who does (-er)', ('いってい', '一定'): 'fixed (set)', ('きる', '斬る'): 'to slash (with a blade)',
    ('しょうがない', ''): "it can't be helped", ('さようなら', ''): 'goodbye', ('のろい', '鈍い'): 'slow (sluggish)',
    ('はめる', '嵌める'): 'to fit in (to put on)', ('おそれいる', '恐れ入る'): 'to be grateful (to be humbled)',
    ('やく', '薬'): 'medicine (drug)', ('より', '寄り'): 'near (to)', ('あえて', '敢えて'): 'dare (to do)',
    ('うけつける', '受け付ける'): 'to accept (applications)', ('くいちがう', '食い違う'): 'to differ (to not match)',
    ('もうける', '設ける'): 'to set up (to establish)', ('つばさ', '翼'): 'wing', ('みせもの', '見せ物'): 'show (spectacle)',
    ('おおはば', '大幅'): 'drastic (large-scale)', ('オンライン', ''): 'online', ('おみやげ', 'お土産'): 'souvenir',
    ('みやげ', '土産'): 'souvenir', ('こたつ', '炬燵'): 'kotatsu (heated table)', ('かんれき', '還暦'): '60th birthday',
    ('おくりがな', '送り仮名'): 'okurigana (kana after a kanji)', ('ふりがな', '振り仮名'): 'furigana (reading over kanji)',
    ('ざぶとん', '座布団'): 'floor cushion', ('かるた', ''): 'karuta (Japanese playing cards)',
    ('ゆかた', '浴衣'): 'yukata (summer kimono)', ('しおから', '塩辛'): 'shiokara (salted seafood)',
}

# Words the lists spell in kana that JMdict files under the wrong kanji: their kanji and meaning.
KANJI_FIX = {
    'とりわけ': ('取り分け', 'especially'),
    'ちょうだい': ('頂戴', 'to receive (humble)'),
}

USAGE = {  # JMdict usage tags -> a few words of context
    'hum': 'humble', 'hon': 'respectful', 'pol': 'polite', 'male': 'used by men', 'fem': 'used by women',
    'fam': 'familiar', 'col': 'casual', 'form': 'formal', 'chn': "children's word", 'abbr': 'short form',
    'sl': 'slang', 'arch': 'old-fashioned', 'dated': 'dated', 'joc': 'joking',
}
COLOURS = {'red', 'blue', 'black', 'white', 'yellow', 'brown', 'green', 'grey', 'gray', 'purple', 'pink', 'orange'}
ADJECTIVES = {'i-adjective', 'na-adjective', 'adjective'}


def trim(gloss):
    """A gloss without long bracketed detail: "monkey (esp. the Japanese macaque, Macaca fuscata)"
    becomes "monkey"; short brackets that give needed context, like "(to the touch)", stay."""
    out, depth, start = [], 0, 0
    keep = ''
    i = 0
    while i < len(gloss):
        if gloss[i] == '(':
            if depth == 0:
                start = i
            depth += 1
        elif gloss[i] == ')' and depth:
            depth -= 1
            if depth == 0:
                part = gloss[start:i + 1]
                # a Latin species name: (Canis (lupus) familiaris), (Pinus spp.), (Bos taurus)
                latin = re.search(r'\b[A-Z][a-z]+ \(?(spp\.|[a-z]+(us|a|is|um|ae|ica|ata|ensis|ii)\b)', part)
                if (len(part) > 27 or latin) and gloss[:start].strip():
                    keep = keep.rstrip()
                else:
                    keep += part
                i += 1
                continue
        if depth == 0:
            keep += gloss[i]
        i += 1
    return keep.strip() or gloss


def same_word(a, b):
    """Two spellings of one English word (flavor / flavour, apologize / apologise)."""
    def norm(w):
        w = w.lower()
        for x, y in (('our', 'or'), ('ise', 'ize'), ('yse', 'yze'), ('tre', 'ter'), ('ll', 'l'), ('ogue', 'og')):
            w = w.replace(x, y)
        return w
    return norm(a) == norm(b)


def add_context(rows):
    """Words that would show the same English word get a few words of context each, so 赤 and 赤い,
    いち and ひとつ, わたし and ぼく can be told apart: 赤 "red (the colour)", 赤い "red (describing a
    thing)", ひとつ "one (counting things)", ぼく "I (used by men)"."""
    def main(r):
        return r['senses'][0].split('; ')[0] if r['senses'] else ''

    groups = defaultdict(list)
    for r in rows:
        groups[main(r).lower()].append(r)

    for key, group in groups.items():
        if len(group) < 2 or not key:
            continue
        kinds = {r['pos'] for r in group}
        taken = {main(r).lower() for r in group}
        for r in group:
            context = ''
            if r['pos'] == 'number':
                native = r['kanji'].endswith('つ') or r['kana'] == 'とお'
                others = [o['kana'] for o in group if o is not r and o['pos'] == 'number'
                          and not (o['kanji'].endswith('つ') or o['kana'] == 'とお')]
                context = 'counting things' if native else (f'same as {others[0]}' if others else '')
            # an adjective next to its own noun (あか, あかい) or pre-noun form (おおきい, おおきな)
            kanas = {o['kana'] for o in group if o is not r}
            if not context and r['pos'] == 'i-adjective' and r['kana'].endswith('い'):
                stem = r['kana'][:-1]
                if stem in kanas or stem + 'な' in kanas:
                    context = 'describing a thing'
            if not context and r['pos'] == 'pre-noun' and r['kana'].endswith('な') and r['kana'][:-1] + 'い' in kanas:
                context = 'before a noun'
            if not context and r['pos'] == 'noun' and key in COLOURS and r['kana'] + 'い' in kanas:
                context = 'the colour'
            if not context:
                tags = [USAGE[m] for m in r['misc'] if m in USAGE][:2]
                context = ', '.join(tags)
            if not context and r['pos'] != 'number':
                # a short usage note, but not the ones about other spellings (壱 in legal documents)
                short = [i for i in r['info'] if len(i) <= 50 and not any(has_kanji(c) for c in i)]
                context = short[0] if short else ''
            if not context and r['pos'] == 'pre-noun':
                context = 'before a noun'
            if not context:
                # another English word of the same meaning, one the other words don't have
                for g in r['glosses'][1:]:
                    if (g.lower() not in taken and g.lower() != key and len(g) <= 30
                            and not same_word(g, key)):
                        context = g
                        break
            if context:
                context = context.replace('; ', ', ')
                head = main(r)
                rest = r['senses'][0][len(head):]
                r['senses'][0] = f'{head} ({context}){rest}'

    # Still the same: one word with two readings (明日 あした, あす) says so.
    final = defaultdict(list)
    for r in rows:
        final[main(r).lower()].append(r)
    for group in final.values():
        if len(group) < 2:
            continue
        for r in group:
            other = next((o['kana'] for o in group if o is not r and o['kanji'] and o['kanji'] == r['kanji']), None)
            if other:
                head = main(r)
                rest = r['senses'][0][len(head):]
                note = f'also read {other}'
                r['senses'][0] = (f'{head[:-1]}, {note})' if head.endswith(')') else f'{head} ({note})') + rest


def guess_pos(word, meaning):
    """A part of speech for a word JMdict does not have, from its ending and meaning."""
    m = meaning.strip().lower()
    if word.endswith('する'):
        return 'suru verb'
    if re.search(r'(ください|ました|ません|いらっしゃい|で|ね)$', word) or m[:1].isupper() or m.startswith(('have a', 'please', 'i\'ve', "that's")):
        return 'expression'
    if m.startswith(('~', '～')) or (len(word) <= 2 and has_kanji(word) and '~' in m):
        return 'suffix'
    if word.endswith('な'):
        return 'na-adjective'
    if word.endswith(('と', 'に')) or m.endswith('ly'):
        return 'adverb'
    if m.startswith('to '):
        return 'verb'
    return 'noun'


def pos_name(tags):
    for tag in tags:
        for prefix, name in POS:
            if tag.startswith(prefix):
                return name
    return ''


def main(jmdict_path, jlpt_dir, out_path):
    words = json.load(open(jmdict_path, encoding='utf-8'))['words']
    by_kanji, by_kana = defaultdict(list), defaultdict(list)
    for e in words:
        for k in e['kanji']:
            by_kanji[k['text']].append(e)
        for k in e['kana']:
            by_kana[k['text']].append(e)

    def common(e):
        return any(k['common'] for k in e['kanji'] + e['kana'])

    def usually_kana(e):
        return bool(e['sense']) and 'uk' in e['sense'][0].get('misc', [])

    def words_of(text):
        # filler words don't count ("one thing" is the list's way of saying "one")
        return set(re.findall(r'[a-z]+', text.lower())) - {'to', 'a', 'an', 'the', 'of', 'e', 'g', 'etc', 'esp',
                                                          'thing', 'things', 'something', 'someone', 's'}

    def find(expr, reading, meaning):
        if has_kanji(expr):
            found = [e for e in by_kanji.get(expr, []) if any(k['text'] == reading for k in e['kana'])]
            found = found or by_kanji.get(expr, [])
        else:
            found = by_kana.get(expr, [])
        if not found:
            return None
        # Several words can share a spelling (ああ "Ah!" and ああ "like that"): take the one whose
        # meanings best match the list's own, then common ones, then (for kana) ones written in kana.
        want = words_of(meaning)
        def score(e):
            glosses = ' '.join(g['text'] for s in e['sense'][:MAX_SENSES] for g in s['gloss'])
            kana_pref = 0 if has_kanji(expr) else (0 if (not e['kanji'] or usually_kana(e)) else 1)
            return (-len(want & words_of(glosses)), kana_pref, not common(e))
        return min(found, key=score)

    out, seen, missed = [], set(), 0
    for level in (5, 4, 3, 2, 1):
        with open(f'{jlpt_dir}/n{level}.csv', encoding='utf-8') as f:
            for row in csv.DictReader(f):
                expr, reading = clean(row['expression']), clean(row['reading'])
                if not expr:
                    continue
                reading = reading or expr
                e = find(expr, reading, row['meaning'])
                # Words listed with a grammar ending (けんかする, なまいきな, しいんと): look up the
                # word without it; the ending tells its part of speech.
                ending_pos = ''
                if not e:
                    for ending, name in (('する', 'suru verb'), ('な', 'na-adjective'), ('と', 'adverb'), ('に', 'adverb')):
                        if expr.endswith(ending) and len(expr) > len(ending) + 1:
                            e = find(expr[:-len(ending)], reading[:-len(ending)] if reading.endswith(ending) else reading,
                                     row['meaning'])
                            if e:
                                ending_pos = name
                                break
                kana = reading if not has_kanji(reading) else (e['kana'][0]['text'] if e else '')
                if not kana:
                    continue
                if has_kanji(expr):
                    kanji = expr
                elif e:
                    forms = [k['text'] for k in e['kanji'] if not BAD_FORM & set(k['tags'])]
                    kanji = forms[0] if forms else ''
                else:
                    kanji = ''
                if kana in KANJI_FIX:
                    kanji = KANJI_FIX[kana][0]
                    OVERRIDES[(kana, kanji)] = KANJI_FIX[kana][1]
                if (kana, kanji) in seen:
                    continue
                seen.add((kana, kanji))

                if e:
                    usable = [s for s in e['sense'] if not SKIP_SENSE & set(s.get('misc', [])) and s['gloss']]
                    usable = usable or [s for s in e['sense'] if s['gloss']][:1]   # never leave a word empty
                    main_glosses = []
                    # The main meaning first: the sense that matches the JLPT list's own first meaning
                    # (あまり is taught as "not very", not JMdict's first sense "remainder").
                    first = re.split(r'[;,\n]', row['meaning'])[0]
                    want = words_of(first)
                    if usable and want:
                        best = max(range(len(usable)),
                                   key=lambda i: (len(want & words_of(' '.join(g['text'] for g in usable[i]['gloss']))), -i))
                        usable.insert(0, usable.pop(best))
                    # The main English word: the gloss of the main sense that best matches the list's
                    # meaning (皆さん is taught as "everyone", though JMdict lists "all" first).
                    main_glosses = [trim(g['text'].replace('; ', ', ')) for g in usable[0]['gloss']] if usable else []
                    if main_glosses and want:
                        pick = max(range(len(main_glosses)), key=lambda i: (len(want & words_of(main_glosses[i])), -i))
                        main_glosses.insert(0, main_glosses.pop(pick))
                    senses = ['; '.join(main_glosses[:MAX_GLOSSES])] if usable else []
                    senses += ['; '.join(g['text'].replace('; ', ', ') for g in s['gloss'][:MAX_GLOSSES]) for s in usable[1:MAX_SENSES]]
                    # The part of speech of the meaning shown (兆 as "sign" is a noun, not a number).
                    main = usable[0] if usable else (e['sense'][0] if e['sense'] else None)
                    pos = ending_pos or (pos_name(main['partOfSpeech']) if main else '')
                    uk = usually_kana(e) or not has_kanji(expr)
                else:
                    missed += 1
                    senses = [row['meaning'].replace('|', '/')]
                    pos, uk = guess_pos(expr, row['meaning']), not has_kanji(expr)

                override = OVERRIDES.get((kana, kanji))
                if override:
                    main_glosses = [override]
                    senses = [override] + senses[1:]
                note = main if e else None
                out.append(dict(level=level, kana=kana, kanji=kanji, uk=uk, pos=pos, senses=senses,
                                glosses=(main_glosses if e and usable else [s.split('; ')[0] for s in senses]),
                                misc=(note.get('misc', []) if note else []), info=(note.get('info', []) if note else [])))

    add_context(out)
    out = [f"{r['level']}\t{r['kana']}\t{r['kanji']}\t{int(r['uk'])}\t{r['pos']}\t"
           + '|'.join(s.replace('\t', ' ').replace('|', '/') for s in r['senses']) for r in out]

    header = ('# Words for Furigana Reader\'s Learn window. JLPT lists: Jonathan Waller (tanos.co.uk, CC BY), '
              'via open-anki-jlpt-decks (MIT). Meanings: JMdict (EDRDG), CC BY-SA. '
              'Columns: level | kana | kanji | usually kana | part of speech | senses')
    with gzip.open(out_path, 'wt', encoding='utf-8') as f:
        f.write(header + '\n' + '\n'.join(out) + '\n')
    counts = {lv: sum(1 for l in out if l.startswith(f'{lv}\t')) for lv in (5, 4, 3, 2, 1)}
    print(f'{len(out)} words {counts}, {missed} without a JMdict match (list meaning kept)')


if __name__ == '__main__':
    if len(sys.argv) != 4:
        sys.exit(__doc__)
    main(*sys.argv[1:])
