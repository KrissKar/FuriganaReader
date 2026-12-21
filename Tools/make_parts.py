"""Builds Data/parts.tsv.br, the parts each JLPT kanji is drawn from, with a meaning for each part.

  python make_parts.py KRAD_UTF8 RADK_UTF8 KANJI_TSV OUT

  KRAD_UTF8  krad_utf8.txt and RADK_UTF8 radk_utf8.txt from https://github.com/tim-harding/kradical
             (assets/outputs): EDRDG's KRADFILE/RADKFILE in UTF-8 (CC BY-SA, EDRDG).
  KANJI_TSV  FuriganaReader/Data/kanji.tsv.br: only its kanji are kept.
  OUT        e.g. FuriganaReader/Data/parts.tsv.br

Output lines:
  P <tab> part <tab> shown as <tab> strokes <tab> meaning     one per part, in RADKFILE order
  K <tab> kanji <tab> parts (no separator)                    one per kanji

Needs: pip install brotli
"""
import sys

from datafile import read_lines, write_text

# Shown instead of the part: ImGui fonts only hold characters up to U+FFFF.
SHOWN_AS = {
    '𠆢': '人',   # person as a roof, as in 今 and 会
    '𠂉': '⺈',   # the bent top of 毎 and 乞
}

# A short meaning for each part, for learners. Parts that are only shapes (ノ, マ, ユ) say so.
MEANINGS = {
    '一': 'one', 'ノ': 'slash (a stroke)', '｜': 'line (a stroke)', '丶': 'dot', '亅': 'hook', '乙': 'second, fishhook',
    'ハ': 'eight (two strokes apart)', '二': 'two', '十': 'ten, cross', '丷': 'horns, two dots', '亠': 'lid',
    '冂': 'border, open frame', '儿': 'legs', '勹': 'wrap', '⺅': 'person', '厶': 'private, oneself',
    '𠆢': 'person (as a roof)', '冖': 'cover', '人': 'person', '又': 'again, right hand', '匕': 'spoon',
    '厂': 'cliff', '𠂉': 'bent top', '卜': 'divination', '冫': 'ice', '凵': 'open box', '几': 'table',
    '刀': 'sword, knife', '⺉': 'knife (at the side)', '匚': 'box', '力': 'power, strength', '卩': 'seal, kneeling person',
    'マ': 'ma shape', '九': 'nine', '入': 'enter', 'ユ': 'yu shape', '乃': 'from (shape)',
    '口': 'mouth, opening', '土': 'earth, ground', '⺾': 'grass, plant', '大': 'big', '小': 'small', '⺡': 'water',
    '幺': 'short thread', '扌': 'hand', '宀': 'roof, house', '女': 'woman', '山': 'mountain', 'ヨ': 'hand (yo shape)',
    '尸': 'body, flag', '廾': 'two hands', '夂': 'walk slowly', '⺖': 'heart, feeling', '⻌': 'road, movement',
    '广': 'building, shelter', '寸': 'inch, measure', '士': 'scholar, samurai', '囗': 'enclosure', '巾': 'cloth',
    '彡': 'hair, brush strokes', '工': 'craft, work', '⺌': 'small (at the top)', '夕': 'evening', '弓': 'bow',
    '⻏': 'village (on the right)', '子': 'child', '干': 'dry, shield', '已': 'already, snake', '⻖': 'hill (on the left)',
    '彳': 'step, going', '⺨': 'beast, dog', '巛': 'river', '弋': 'stake, arrow', '屮': 'sprout',
    '廴': 'long stride', '尢': 'lame', '川': 'river', '亡': 'perish, gone', '也': 'also', '彑': "pig's head",
    '及': 'reach', '久': 'long time',
    '日': 'sun, day', '木': 'tree, wood', '月': 'moon, body', '⺣': 'fire (dots)', '王': 'king, jewel', '止': 'stop',
    '心': 'heart, mind', '戈': 'halberd', '火': 'fire', '攵': 'strike, action', '爪': 'claw', '曰': 'say',
    '方': 'direction, way', '水': 'water', '斤': 'axe', '比': 'compare', '欠': 'lack, yawn', '殳': 'weapon, strike',
    '氏': 'clan', '牛': 'cow', '⺹': 'old (at the top)', '勿': 'do not', '⺭': 'altar, spirit', '爿': 'split wood',
    '戸': 'door', '犬': 'dog', '歹': 'death, bones', '支': 'branch, support', '巴': 'comma, snake', '手': 'hand',
    '元': 'origin', '父': 'father', '爻': 'crossing', '文': 'writing', '毋': 'do not', '片': 'piece, one side',
    '斗': 'ladle, measure', '五': 'five', '屯': 'camp', '井': 'well', '无': 'nothing', '尤': 'especially',
    '毛': 'fur, hair', '气': 'steam, spirit',
    '田': 'rice field', '目': 'eye', '立': 'stand', '禾': 'grain', '⺲': 'net', '白': 'white', '石': 'stone',
    '皿': 'dish', '⽧': 'sickness', '⻂': 'clothing (at the side)', '矢': 'arrow', '示': 'show, altar', '甘': 'sweet',
    '疋': 'leg, bolt of cloth', '用': 'use', '矛': 'spear', '⽱': 'track', '冊': 'book', '穴': 'hole, cave',
    '生': 'life, birth', '玄': 'dark, mysterious', '世': 'world, generation', '母': 'mother', '癶': 'footsteps',
    '牙': 'tusk, fang', '皮': 'skin', '瓦': 'tile', '巨': 'huge',
    '虫': 'insect', '糸': 'thread', '竹': 'bamboo', '米': 'rice', '衣': 'clothing', '耳': 'ear', '臼': 'mortar',
    '羽': 'feathers, wings', '羊': 'sheep', '虍': 'tiger', '西': 'west', '艮': 'stopping', '自': 'self, nose',
    '舟': 'boat', '而': 'and, beard', '聿': 'brush', '缶': 'jar', '至': 'arrive', '行': 'go, line', '舌': 'tongue',
    '耒': 'plough', '瓜': 'melon', '血': 'blood', '色': 'colour', '肉': 'meat',
    '貝': 'shell, money', '言': 'words, say', '車': 'cart, car', '足': 'foot, leg', '豆': 'bean', '酉': 'sake jar',
    '豕': 'pig', '里': 'village', '辛': 'bitter, spicy', '見': 'see', '臣': 'retainer', '角': 'horn, corner',
    '走': 'run', '辰': 'dragon (zodiac)', '舛': 'opposite feet', '谷': 'valley', '釆': 'separate', '豸': 'beast, badger',
    '身': 'body', '赤': 'red', '麦': 'wheat',
    '金': 'gold, metal', '隹': 'small bird', '門': 'gate', '雨': 'rain', '長': 'long, leader', '非': 'not, wrong',
    '青': 'blue, green', '免': 'excuse, escape', '隶': 'capture', '奄': 'cover', '岡': 'hill', '斉': 'equal, alike',
    '頁': 'head, page', '革': 'leather', '音': 'sound', '食': 'eat, food', '風': 'wind', '品': 'goods',
    '韭': 'leek', '面': 'face, mask', '首': 'neck, head', '香': 'fragrance', '飛': 'fly',
    '馬': 'horse', '髟': 'long hair', '骨': 'bone', '鬼': 'demon, ghost', '韋': 'tanned leather', '高': 'tall, high',
    '鬲': 'cauldron', '竜': 'dragon', '鬥': 'fight', '鬯': 'herbs',
    '魚': 'fish', '鳥': 'bird', '鹿': 'deer', '黒': 'black', '黄': 'yellow', '麻': 'hemp', '啇': 'root',
    '亀': 'turtle', '鹵': 'salt', '歯': 'tooth', '無': 'nothing, without', '黍': 'millet', '黹': 'embroidery',
    '鼠': 'rat, mouse', '黽': 'frog', '鼓': 'drum', '鼎': 'three-legged pot', '齊': 'even, alike', '鼻': 'nose',
    '龠': 'flute',
}


def main(krad_path, radk_path, kanji_path, out_path):
    parts = []
    for line in open(radk_path, encoding='utf-8'):
        f = line.split()
        if len(f) >= 2:
            parts.append((f[0], int(f[1])))
    missing = [p for p, _ in parts if p not in MEANINGS]
    if missing:
        raise SystemExit('No meaning for: ' + ' '.join(missing))

    jlpt = []
    for line in read_lines(kanji_path):
        if line and not line.startswith('#'):
            jlpt.append(line.split('\t', 1)[0])
    jlpt_set = set(jlpt)

    order = {p: i for i, (p, _) in enumerate(parts)}
    krad = {}
    for line in open(krad_path, encoding='utf-8'):
        if ':' not in line:
            continue
        kanji, rest = line.split(':', 1)
        kanji = kanji.strip()
        if kanji in jlpt_set:
            krad[kanji] = sorted(set(rest.split()), key=lambda p: order.get(p, 999))

    used = {p for ps in krad.values() for p in ps}
    unknown = used - set(order)
    if unknown:
        raise SystemExit('Parts not in RADKFILE: ' + ' '.join(sorted(unknown)))

    with write_text(out_path) as out:
        out.write('# Kanji parts: KRADFILE/RADKFILE (EDRDG, CC BY-SA), via tim-harding/kradical. Meanings: Tools/make_parts.py.\n')
        for p, strokes in parts:
            if p in used:
                out.write(f'P\t{p}\t{SHOWN_AS.get(p, p)}\t{strokes}\t{MEANINGS[p]}\n')
        for k in jlpt:
            if k in krad:
                out.write(f'K\t{k}\t{"".join(krad[k])}\n')
    print(f'{len(krad)} of {len(jlpt)} kanji, {len(used)} parts used')
    without = [k for k in jlpt if k not in krad]
    if without:
        print('no parts for:', ' '.join(without))


if __name__ == '__main__':
    if len(sys.argv) != 5:
        print(__doc__)
    else:
        main(*sys.argv[1:])
